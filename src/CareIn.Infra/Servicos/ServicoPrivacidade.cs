using System.Globalization;
using CareIn.Core;
using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== OS DIREITOS DO TITULAR =====================
///
/// A clínica é a controladora; o CareIn dá as ferramentas:
///   • consentimento para mensagem automática: estado (lista negra) e histórico que nunca se apaga;
///   • pedidos do titular registrados pela recepção, com prazo de 15 dias e conclusão pelo dono;
///   • acesso: exportação em JSON de tudo que a clínica guarda do paciente;
///   • exclusão "do que a lei permite": anonimiza o CADASTRO de quem nunca foi atendido. Quem chegou a
///     ser atendido tem prontuário com retenção legal (20 anos): o cadastro fica, e o pedido é
///     respondido com o motivo. Consulta ainda marcada precisa ser cancelada antes.
/// ======================================================================</summary>
public sealed class ServicoPrivacidade(CareInDbContext db, IContextoClinica contexto, LeitorDeAgenda leitor, TimeProvider relogio)
    : IServicoPrivacidade
{
    public const int MaxMensagensNaExportacao = 5000;

    private static readonly EstadoConsulta[] ComAtendimento =
        [EstadoConsulta.Atendida, EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento];
    private static readonly EstadoConsulta[] AindaMarcadas =
        [EstadoConsulta.Agendada, EstadoConsulta.Confirmada, EstadoConsulta.Solicitada];

    public async Task<PrivacidadePaciente> PacienteAsync(long pacienteId, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var p = await db.Pacientes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pacienteId, ct) ?? throw new NaoEncontradoException();
        var naoQuer = p.Telefone is { } t && await db.NumerosListaNegra.AnyAsync(n => n.TelefoneChave == t, ct);
        var motivo = await MotivoNaoAnonimizaAsync(p, ct);
        return new PrivacidadePaciente(naoQuer, await ConsentimentosAsync(p.Telefone, fuso, ct),
            await SolicitacoesDtoAsync(db.SolicitacoesTitular.Where(s => s.PacienteId == pacienteId), fuso, ct), motivo is null, motivo,
            TextosContatos.Autorizacao.Texto(p.AutorizacaoLembrete), await OrigemAsync(p, fuso, ct));
    }

    /// <summary>De onde o cadastro veio, quando veio de uma importação: a declaração de quem importou.</summary>
    private async Task<string?> OrigemAsync(Paciente p, string fuso, CancellationToken ct)
    {
        if (p.ImportacaoAgendaId is { } agenda)
        {
            var a = await db.ImportacoesAgenda.AsNoTracking().Where(i => i.Id == agenda)
                .Join(db.Usuarios, i => i.CriadoPor, u => u.Id, (i, u) => new { i.CriadoEm, u.Nome }).FirstAsync(ct);
            return $"Veio com a agenda já marcada, importada em {HorarioDaClinica.ParaLocal(a.CriadoEm, fuso):dd/MM/yyyy} por {a.Nome}.";
        }
        if (p.ImportacaoId is not { } id) return null;
        var x = await db.ImportacoesContatos.AsNoTracking().Where(i => i.Id == id)
            .Join(db.Usuarios, i => i.CriadoPor, u => u.Id, (i, u) => new { i, u.Nome }).FirstAsync(ct);
        return $"Importado em {HorarioDaClinica.ParaLocal(x.i.CriadoEm, fuso):dd/MM/yyyy} por {x.Nome}. Origem: {ServicoContatos.NomeDaOrigem(x.i)}.";
    }

    public async Task AutorizarLembretesAsync(long pacienteId, NovaAutorizacaoLembrete autorizacao, CancellationToken ct)
    {
        var p = await db.Pacientes.FirstOrDefaultAsync(x => x.Id == pacienteId, ct) ?? throw new NaoEncontradoException();
        var como = Opcional(autorizacao.Como, 200, "Como a pessoa autorizou") ?? throw new RegraDeNegocioException("Escreva como a pessoa autorizou. Ex.: no balcão.");
        if (p.AutorizacaoLembrete == AutorizacaoLembrete.Autorizado) return;
        if (p.Telefone is null) throw new RegraDeNegocioException("Cadastre o WhatsApp do paciente antes.");
        await ServicoLembretes.AutorizarAsync(db, contexto.ClinicaId, contexto.UsuarioId, p, como, relogio.GetUtcNow().UtcDateTime, ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.LembreteAutorizado, $"paciente:{p.Id}");
        await db.SaveChangesAsync(ct);
    }

    public async Task<ExportacaoPaciente> ExportarAsync(long pacienteId, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var p = await db.Pacientes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pacienteId, ct) ?? throw new NaoEncontradoException();
        var clinica = await db.Clinicas.AsNoTracking().Select(c => c.Nome).FirstAsync(ct);

        var consultas = await (
                from c in db.Consultas
                join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                from t in db.TiposConsulta.Where(t => t.Id == c.TipoConsultaId).DefaultIfEmpty()
                where c.PacienteId == pacienteId
                orderby c.Inicio
                select new { c.Inicio, prof.Nome, Tipo = t == null ? null : t.Nome, c.Estado, c.Canal })
            .AsNoTracking().ToListAsync(ct);
        var lista = await db.ListaEspera.AsNoTracking().Where(e => e.PacienteId == pacienteId).OrderBy(e => e.CriadoEm)
            .Select(e => new { e.Estado, e.CriadoEm }).ToListAsync(ct);
        var mensagens = p.Telefone is null ? [] : await (
                from m in db.Mensagens
                join cv in db.Conversas on m.ConversaId equals cv.Id
                where cv.TelefoneChave == p.Telefone
                orderby m.CriadoEm descending
                select new { m.CriadoEm, m.Direcao, m.Texto, m.TipoMidia })
            .AsNoTracking().Take(MaxMensagensNaExportacao).ToListAsync(ct);

        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PacienteExportado, $"paciente:{p.Id}");
        await db.SaveChangesAsync(ct);

        return new ExportacaoPaciente(Local(relogio.GetUtcNow().UtcDateTime, fuso), clinica,
            new ExportCadastro(p.Nome, p.Telefone is { } tel ? CanonicalizadorTelefone.Formatar(tel) : null, p.Email,
                p.DataNascimento?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), p.Cpf, p.Observacao, Local(p.CriadoEm, fuso), await OrigemAsync(p, fuso, ct)),
            consultas.Select(c => new ExportConsulta(Local(c.Inicio, fuso), c.Nome, c.Tipo, EstadosDaConsulta.Nome(c.Estado),
                TextosConsulta.Canal.Texto(c.Canal))).ToList(),
            await ConsentimentosAsync(p.Telefone, fuso, ct),
            lista.Select(e => new ExportListaEspera(TextosListaEspera.EstadoEntrada.Texto(e.Estado), Local(e.CriadoEm, fuso))).ToList(),
            mensagens.OrderBy(m => m.CriadoEm).Select(m => new ExportMensagem(Local(m.CriadoEm, fuso), TextosWhatsapp.Direcao.Texto(m.Direcao), m.Texto,
                m.TipoMidia == TipoMidia.Nenhum ? null : TextosWhatsapp.TipoMidia.Texto(m.TipoMidia))).ToList(),
            await SolicitacoesDtoAsync(db.SolicitacoesTitular.Where(s => s.PacienteId == pacienteId), fuso, ct));
    }

    public async Task AnonimizarAsync(long pacienteId, CancellationToken ct)
    {
        var p = await db.Pacientes.FirstOrDefaultAsync(x => x.Id == pacienteId, ct) ?? throw new NaoEncontradoException();
        if (await MotivoNaoAnonimizaAsync(p, ct) is { } motivo) throw new RegraDeNegocioException(motivo, conflito: true);
        p.Nome = $"Paciente anonimizado {p.Id}";
        p.Telefone = null;
        p.Email = null;
        p.Cpf = null;
        p.DataNascimento = null;
        p.Observacao = null;
        p.Ativo = false;
        p.AtualizadoEm = relogio.GetUtcNow().UtcDateTime;
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PacienteAnonimizado, $"paciente:{p.Id}");
        await db.SaveChangesAsync(ct);
    }

    private async Task<string?> MotivoNaoAnonimizaAsync(Paciente p, CancellationToken ct)
    {
        if (!p.Ativo && p.Telefone is null && p.Cpf is null && p.Nome.StartsWith("Paciente anonimizado", StringComparison.Ordinal))
            return "Este cadastro já foi anonimizado.";
        if (await db.Consultas.AnyAsync(c => c.PacienteId == p.Id && ComAtendimento.Contains(c.Estado), ct))
            return "O paciente já foi atendido: o cadastro fica guardado pelo prazo legal do prontuário (20 anos). Responda o pedido com este motivo.";
        if (await db.Consultas.AnyAsync(c => c.PacienteId == p.Id && AindaMarcadas.Contains(c.Estado), ct))
            return "O paciente tem consulta marcada: cancele antes de anonimizar.";
        if (await db.ListaEspera.AnyAsync(e => e.PacienteId == p.Id
                && (e.Estado == EstadoEntradaLista.Aguardando || e.Estado == EstadoEntradaLista.Ofertada), ct))
            return "O paciente está na lista de espera: tire-o da lista antes de anonimizar.";
        return null;
    }

    // ==================================================================== pedidos do titular
    public async Task<IReadOnlyList<SolicitacaoTitularDto>> SolicitacoesAsync(string? estado, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        IQueryable<SolicitacaoTitular> q = db.SolicitacoesTitular;
        if (!string.IsNullOrWhiteSpace(estado))
        {
            var e = TextosLgpd.EstadoSolicitacao.DoTexto(estado.Trim()) ?? throw new RegraDeNegocioException("Estado desconhecido.");
            q = q.Where(s => s.Estado == e);
        }
        return await SolicitacoesDtoAsync(q, fuso, ct);
    }

    public async Task<SolicitacaoTitularDto> RegistrarAsync(NovaSolicitacaoTitular nova, CancellationToken ct)
    {
        var tipo = TextosLgpd.TipoSolicitacao.DoTexto(nova.Tipo?.Trim()) ?? throw new RegraDeNegocioException(
            "Tipo desconhecido. Use acesso, correcao, exclusao, oposicao ou informacao.");
        string? nomePaciente = null;
        if (nova.PacienteId is { } pid)
            nomePaciente = await db.Pacientes.AsNoTracking().Where(p => p.Id == pid).Select(p => p.Nome).FirstOrDefaultAsync(ct)
                           ?? throw new NaoEncontradoException("Paciente não encontrado.");
        var nome = string.IsNullOrWhiteSpace(nova.Nome) ? nomePaciente : nova.Nome.Trim();
        if (string.IsNullOrEmpty(nome)) throw new RegraDeNegocioException("Informe o nome de quem pediu.");
        if (nome.Length > Paciente.MaxNome) throw new RegraDeNegocioException($"O nome passa de {Paciente.MaxNome} caracteres.");
        var agora = relogio.GetUtcNow().UtcDateTime;
        var s = new SolicitacaoTitular
        {
            ClinicaId = contexto.ClinicaId, PacienteId = nova.PacienteId, Nome = nome, Contato = ContatoDoTitular(nova.Canal, nova.Contato),
            Tipo = tipo, Detalhe = Opcional(nova.Detalhe, SolicitacaoTitular.MaxTexto, "O detalhe"), RecebidaEm = agora,
            PrazoEm = agora.AddDays(SolicitacaoTitular.PrazoDias), RegistradaPor = contexto.UsuarioId
        };
        db.SolicitacoesTitular.Add(s);
        await db.SaveChangesAsync(ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.SolicitacaoTitularRegistrada,
            $"solicitacao:{s.Id}:{TextosLgpd.TipoSolicitacao.Texto(tipo)}");
        await db.SaveChangesAsync(ct);
        return (await SolicitacoesDtoAsync(db.SolicitacoesTitular.Where(x => x.Id == s.Id), await leitor.FusoAsync(ct), ct))[0];
    }

    public async Task<PrazoSolicitacaoDto> PrazoNovaSolicitacaoAsync(CancellationToken ct) =>
        new(SolicitacaoTitular.PrazoDias, Local(relogio.GetUtcNow().UtcDateTime.AddDays(SolicitacaoTitular.PrazoDias), await leitor.FusoAsync(ct)));

    /// <summary>Contato guiado: WhatsApp com DDD (gravado formatado) ou e-mail válido; o canal vai junto
    /// no texto, para quem for responder saber por onde. Sem canal, texto livre como antes.</summary>
    private static string? ContatoDoTitular(string? canal, string? contato)
    {
        switch (canal?.Trim().ToLowerInvariant())
        {
            case null or "":
                return Opcional(contato, 200, "O contato");
            case "whatsapp":
                if (string.IsNullOrWhiteSpace(contato)) throw new RegraDeNegocioException("Informe o WhatsApp para a resposta.");
                if (!CanonicalizadorTelefone.EhValido(contato))
                    throw new RegraDeNegocioException("WhatsApp inválido. Use DDD e número, como (84) 98888-7777.");
                return "WhatsApp " + CanonicalizadorTelefone.Formatar(contato);
            case "email":
                if (string.IsNullOrWhiteSpace(contato)) throw new RegraDeNegocioException("Informe o e-mail para a resposta.");
                return "E-mail " + Validacao.Email(contato);
            default:
                throw new RegraDeNegocioException("Canal de contato desconhecido. Use whatsapp ou email.");
        }
    }

    public async Task<SolicitacaoTitularDto> ConcluirAsync(long id, ConclusaoSolicitacao conclusao, CancellationToken ct)
    {
        var s = await db.SolicitacoesTitular.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        if (s.Estado != EstadoSolicitacaoTitular.Aberta) throw new RegraDeNegocioException("Este pedido já foi concluído.", conflito: true);
        var resposta = Opcional(conclusao.Resposta, SolicitacaoTitular.MaxTexto, "A resposta");
        if (!conclusao.Atendida && resposta is null) throw new RegraDeNegocioException("Ao recusar, escreva o motivo dado ao paciente.");
        s.Estado = conclusao.Atendida ? EstadoSolicitacaoTitular.Atendida : EstadoSolicitacaoTitular.Recusada;
        s.Resposta = resposta;
        s.ConcluidaEm = relogio.GetUtcNow().UtcDateTime;
        s.ConcluidaPor = contexto.UsuarioId;
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.SolicitacaoTitularConcluida,
            $"solicitacao:{s.Id}:{TextosLgpd.EstadoSolicitacao.Texto(s.Estado)}");
        await db.SaveChangesAsync(ct);
        return (await SolicitacoesDtoAsync(db.SolicitacoesTitular.Where(x => x.Id == s.Id), await leitor.FusoAsync(ct), ct))[0];
    }

    // ==================================================================== encarregado
    public async Task<EncarregadoDto> EncarregadoAsync(CancellationToken ct)
    {
        var c = await db.Clinicas.AsNoTracking().FirstAsync(ct);
        return new EncarregadoDto(c.EncarregadoNome, c.EncarregadoContato);
    }

    public async Task<EncarregadoDto> AlterarEncarregadoAsync(EncarregadoDto e, CancellationToken ct)
    {
        var c = await db.Clinicas.FirstAsync(ct);
        c.EncarregadoNome = Opcional(e.Nome, 120, "O nome do encarregado");
        c.EncarregadoContato = Opcional(e.Contato, 200, "O contato do encarregado");
        if ((c.EncarregadoNome is null) != (c.EncarregadoContato is null))
            throw new RegraDeNegocioException("Informe o nome e o contato do encarregado (ou deixe os dois vazios).");
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.EncarregadoAlterado, $"clinica:{c.Id}");
        await db.SaveChangesAsync(ct);
        return new EncarregadoDto(c.EncarregadoNome, c.EncarregadoContato);
    }

    // ==================================================================== apoio
    private async Task<IReadOnlyList<ConsentimentoDto>> ConsentimentosAsync(string? telefoneChave, string fuso, CancellationToken ct)
    {
        if (telefoneChave is null) return [];
        var linhas = await (
                from c in db.ConsentimentosMensagem
                from u in db.Usuarios.Where(u => u.Id == c.UsuarioId).DefaultIfEmpty()
                where c.TelefoneChave == telefoneChave
                orderby c.Quando descending, c.Id descending
                select new { c.Acao, c.Motivo, Usuario = u == null ? null : u.Nome, c.Quando })
            .AsNoTracking().ToListAsync(ct);
        return linhas.Select(l => new ConsentimentoDto(TextosLgpd.Consentimento.Texto(l.Acao), l.Motivo, l.Usuario, Local(l.Quando, fuso))).ToList();
    }

    private async Task<IReadOnlyList<SolicitacaoTitularDto>> SolicitacoesDtoAsync(IQueryable<SolicitacaoTitular> q, string fuso, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var lista = await q.AsNoTracking().OrderBy(s => s.Estado != EstadoSolicitacaoTitular.Aberta).ThenBy(s => s.PrazoEm).ThenByDescending(s => s.Id)
            .Take(500).ToListAsync(ct);
        return lista.Select(s => new SolicitacaoTitularDto(s.Id, s.PacienteId, s.Nome, s.Contato, TextosLgpd.TipoSolicitacao.Texto(s.Tipo),
            TextosLgpd.EstadoSolicitacao.Texto(s.Estado), s.Detalhe, s.Resposta, Local(s.RecebidaEm, fuso), Local(s.PrazoEm, fuso),
            s.Estado == EstadoSolicitacaoTitular.Aberta && s.PrazoEm < agora, s.ConcluidaEm is { } c ? Local(c, fuso) : null)).ToList();
    }

    private static string Local(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string? Opcional(string? texto, int max, string campo)
    {
        var t = texto?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (t.Length > max) throw new RegraDeNegocioException($"{campo} passa de {max} caracteres.");
        return t;
    }
}
