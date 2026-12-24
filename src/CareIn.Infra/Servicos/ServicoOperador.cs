using System.Globalization;
using System.Security.Cryptography;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CareIn.Infra.Servicos;

/// <summary>===================== O PAINEL DO OPERADOR SOFTIO (FASE 4, BLOCO 6) =====================
///
/// Roda SEM clínica no contexto (rota do operador, `X-Chave-Admin`): toda leitura é
/// `IgnoreQueryFilters` com a clínica EXPLÍCITA, e a métrica do piloto é calculada num escopo próprio
/// com `ContextoDeFundo.Assumir` — o mesmo cálculo que a dona vê no Início.
///
/// O que o operador NÃO vê: paciente (nome, telefone, CPF), conversa, mensagem, prontuário. Só a
/// clínica como cliente: cadastro, equipe, WhatsApp e números agregados.
///
/// O que o operador NÃO faz: definir ou ver senha. Convite só para quem ainda não aceitou; link de nova
/// senha só para um dono (`ServicoNovaSenha`), que é quem cria a senha.
/// Bloquear não apaga nada: `ativa = false` fecha login e sessões e para tudo que sai.
/// ==========================================================================================</summary>
public sealed class ServicoOperador(
    CareInDbContext db, TimeProvider relogio, IServiceScopeFactory escopos, IEsquecerSessao sessoes, IServicoPlanos planos) : IServicoOperador
{
    public const int MaxMotivo = 300;
    public const int EventosNoDetalhe = 20;

    /// <summary>As ações do operador na trilha da clínica (o detalhe mostra as últimas).</summary>
    private static readonly string[] AcoesDoOperador =
    [
        AcoesTrilha.ClinicaCriada, AcoesTrilha.ClinicaBloqueada, AcoesTrilha.ClinicaDesbloqueada,
        AcoesTrilha.ConviteReenviadoPeloOperador, AcoesTrilha.LinkNovaSenhaGerado, AcoesTrilha.WhatsappOficialAlterado, AcoesTrilha.LimiteConexoesAlterado,
        AcoesTrilha.PlanoDaClinicaAlterado, AcoesTrilha.CobrancaPaga, AcoesTrilha.CobrancaRecusada,
        AcoesTrilha.PedidoDePlanoRecusado, AcoesTrilha.DemonstracaoAlterada,
        AcoesTrilha.DescontoConcedido, AcoesTrilha.DescontoEncerrado
    ];

    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<ClinicaDoOperador>> ListarAsync(CancellationToken ct)
    {
        var ids = await db.Clinicas.IgnoreQueryFilters().AsNoTracking().OrderBy(c => c.Nome).Select(c => c.Id).ToListAsync(ct);
        return await LinhasAsync(ids, ct);
    }

    public async Task<DetalheClinicaOperador> DetalharAsync(long clinicaId, CancellationToken ct)
    {
        var linha = (await LinhasAsync([clinicaId], ct)).FirstOrDefault()
                    ?? throw new NaoEncontradoException("Clínica não encontrada.");
        var cli = await db.Clinicas.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == clinicaId).Select(c => new { c.FusoHorario, c.PortalAtivo }).FirstAsync(ct);

        var usuarios = (await db.Usuarios.IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.ClinicaId == clinicaId).OrderBy(u => u.Nome).ToListAsync(ct))
            .Select(u => new UsuarioDoOperador(u.Id, u.Nome, u.Email, Papeis.Texto(u.Papel), u.Ativo, u.ConvitePendente,
                Hora(u.ConviteExpiraEm, cli.FusoHorario), Hora(u.UltimoAcessoEm, cli.FusoHorario)))
            .ToList();

        var conexoes = (await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.ClinicaId == clinicaId).OrderBy(c => c.Nome).ToListAsync(ct))
            .Select(c => new ConexaoDoOperador(c.Id, c.Nome, TextosWhatsapp.Canal.Texto(c.Canal), TextosWhatsapp.Status.Texto(c.Status),
                Hora(c.StatusEm, cli.FusoHorario), c.Qualidade is { } q ? TextosWhatsapp.Qualidade.Texto(q) : null))
            .ToList();

        var nomes = await db.Planos.AsNoTracking().Select(p => new { p.Id, p.Codigo, p.Nome }).ToListAsync(ct);
        var nomeDoPlano = new Dictionary<string, string>();
        foreach (var p in nomes) nomeDoPlano[p.Codigo] = p.Nome;
        foreach (var p in nomes) nomeDoPlano[p.Id.ToString(CultureInfo.InvariantCulture)] = p.Nome;
        var pessoas = usuarios.ToDictionary(u => u.Id, u => u.Nome);
        var eventos = (await db.EventosAcesso.IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.ClinicaId == clinicaId && e.UsuarioId == null && AcoesDoOperador.Contains(e.Acao))
                .OrderByDescending(e => e.Quando).ThenByDescending(e => e.Id).Take(EventosNoDetalhe).ToListAsync(ct))
            .Select(e => new EventoDoOperador(Hora(e.Quando, cli.FusoHorario)!, e.Acao,
                HistoricoDoOperador.Detalhe(e.Acao, e.Alvo, nomeDoPlano, pessoas)))
            .ToList();

        // A métrica do piloto: o mesmo cálculo do Início da clínica (últimos 30 dias), só números.
        MetricasDto metricas;
        using (var escopo = escopos.CreateScope())
        {
            escopo.ServiceProvider.GetRequiredService<ContextoDeFundo>().Assumir(clinicaId);
            metricas = await escopo.ServiceProvider.GetRequiredService<IServicoPainel>().MetricasAsync(null, null, ct);
        }

        return new DetalheClinicaOperador(linha, cli.FusoHorario, cli.PortalAtivo, usuarios, conexoes, metricas, eventos,
            await planos.DescontoDaClinicaAsync(clinicaId, ct));
    }

    // ==================================================================== bloquear
    public async Task<ClinicaDoOperador> BloquearAsync(long clinicaId, string? motivo, string? ip, CancellationToken ct)
    {
        var texto = motivo?.Trim();
        if (string.IsNullOrEmpty(texto))
            throw new RegraDeNegocioException("Escreva o motivo do bloqueio: ele fica registrado na trilha da clínica.");
        if (texto.Length > MaxMotivo) throw new RegraDeNegocioException($"O motivo tem no máximo {MaxMotivo} caracteres.");

        var clinica = await ClinicaAsync(clinicaId, ct);
        if (!clinica.Ativa) throw new RegraDeNegocioException("A clínica já está bloqueada.", conflito: true);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        clinica.Ativa = false;
        clinica.BloqueadaEm = Agora;
        clinica.MotivoBloqueio = texto;
        var usuarios = await DerrubarSessoesAsync(clinicaId, ct);
        ServicoTrilha.Registrar(db, relogio, clinicaId, null, AcoesTrilha.ClinicaBloqueada, $"motivo:{texto}", ip);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        foreach (var u in usuarios) sessoes.Encerrar(u.Id, u.VersaoSessao);

        return (await LinhasAsync([clinicaId], ct))[0];
    }

    public async Task<ClinicaDoOperador> DesbloquearAsync(long clinicaId, string? ip, CancellationToken ct)
    {
        var clinica = await ClinicaAsync(clinicaId, ct);
        if (clinica.Ativa) throw new RegraDeNegocioException("A clínica não está bloqueada.", conflito: true);

        clinica.Ativa = true;
        clinica.BloqueadaEm = null;
        clinica.MotivoBloqueio = null;
        ServicoTrilha.Registrar(db, relogio, clinicaId, null, AcoesTrilha.ClinicaDesbloqueada, null, ip);
        await db.SaveChangesAsync(ct);
        // A conferência de sessão guardou "clínica inativa" por até 30 s: esquece, para o login novo valer já.
        foreach (var id in await db.Usuarios.IgnoreQueryFilters().Where(u => u.ClinicaId == clinicaId).Select(u => u.Id).ToListAsync(ct))
            sessoes.Esquecer(id);

        return (await LinhasAsync([clinicaId], ct))[0];
    }

    /// <summary>A versão de sessão sobe: o token de antes do bloqueio não volta a valer no desbloqueio
    /// (todo mundo entra de novo), e a conexão ao vivo que tentar reconectar é recusada.</summary>
    private async Task<List<Usuario>> DerrubarSessoesAsync(long clinicaId, CancellationToken ct)
    {
        var usuarios = await db.Usuarios.IgnoreQueryFilters().Where(u => u.ClinicaId == clinicaId).OrderBy(u => u.Id).ToListAsync(ct);
        foreach (var u in usuarios) await Sessoes.SubirVersaoAsync(db, u, MotivoFimSessao.AcessoAlterado, Agora, ct);
        return usuarios;
    }

    /// <summary>O selo de demonstração não muda nada na clínica: só tira ela das contas de ativação.</summary>
    public async Task<ClinicaDoOperador> MarcarDemonstracaoAsync(long clinicaId, bool demonstracao, string? ip, CancellationToken ct)
    {
        var clinica = await ClinicaAsync(clinicaId, ct);
        if (clinica.Demonstracao != demonstracao)
        {
            clinica.Demonstracao = demonstracao;
            ServicoTrilha.Registrar(db, relogio, clinicaId, null, AcoesTrilha.DemonstracaoAlterada, demonstracao ? "marcada" : "desmarcada", ip);
            await db.SaveChangesAsync(ct);
        }
        return (await LinhasAsync([clinicaId], ct))[0];
    }

    // ==================================================================== convite
    public async Task<ConviteDoOperador> ReenviarConviteAsync(long clinicaId, long usuarioId, string? ip, CancellationToken ct)
    {
        var clinica = await ClinicaAsync(clinicaId, ct);
        var usuario = await db.Usuarios.IgnoreQueryFilters()
                          .FirstOrDefaultAsync(u => u.Id == usuarioId && u.ClinicaId == clinicaId, ct)
                      ?? throw new NaoEncontradoException("Pessoa não encontrada nesta clínica.");
        // O convite não serve para trocar a senha de quem já entrou: para isso há o link de nova senha.
        if (!usuario.ConvitePendente)
            throw new RegraDeNegocioException("Esta pessoa já aceitou o convite. Se esqueceu a senha, precisa de um link de nova senha.", conflito: true);
        if (!usuario.Ativo) throw new RegraDeNegocioException("Esta pessoa está desativada na clínica.", conflito: true);
        if (!clinica.Ativa) throw new RegraDeNegocioException("A clínica está bloqueada: desbloqueie antes de reenviar.", conflito: true);

        var token = NovoToken();
        usuario.ConviteHash = ServicoEquipe.HashDoToken(token);
        usuario.ConviteExpiraEm = Agora.Add(ServicoEquipe.ValidadeConvite);
        ServicoTrilha.Registrar(db, relogio, clinicaId, null, AcoesTrilha.ConviteReenviadoPeloOperador, $"usuario:{usuario.Id}", ip);
        await db.SaveChangesAsync(ct);

        return new ConviteDoOperador(usuario.Id, token, Hora(usuario.ConviteExpiraEm, clinica.FusoHorario)!);
    }

    public static string NovoToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    // ==================================================================== leitura
    private async Task<Clinica> ClinicaAsync(long id, CancellationToken ct) =>
        await db.Clinicas.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == id, ct)
        ?? throw new NaoEncontradoException("Clínica não encontrada.");

    private async Task<List<ClinicaDoOperador>> LinhasAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var clinicas = await db.Clinicas.IgnoreQueryFilters().AsNoTracking()
            .Where(c => ids.Contains(c.Id)).OrderBy(c => c.Nome).ToListAsync(ct);

        var usuarios = await db.Usuarios.IgnoreQueryFilters().AsNoTracking()
            .Where(u => ids.Contains(u.ClinicaId))
            .GroupBy(u => u.ClinicaId)
            .Select(g => new
            {
                ClinicaId = g.Key,
                Ativos = g.Count(u => u.Ativo && u.SenhaHash != null),
                Pendentes = g.Count(u => u.Ativo && u.SenhaHash == null),
                Ultimo = g.Max(u => u.UltimoAcessoEm)
            })
            .ToDictionaryAsync(x => x.ClinicaId, ct);

        var conexoes = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => ids.Contains(c.ClinicaId))
            .GroupBy(c => c.ClinicaId)
            .Select(g => new { ClinicaId = g.Key, Total = g.Count(), Conectados = g.Count(c => c.Status == StatusConexao.Conectado && c.ProblemaConferencia == null),
                // O cadastro do número que já conectou, e não ConectadoEm: este é regravado a cada reconexão
                // e zeraria a contagem justamente de quem vive caindo.
                Primeira = g.Min(c => c.ConectadoEm != null || c.Status == StatusConexao.Conectado ? c.CriadoEm : (DateTime?)null) })
            .ToDictionaryAsync(x => x.ClinicaId, ct);

        var alertas = await db.EventosConexao.IgnoreQueryFilters().AsNoTracking()
            .Where(e => ids.Contains(e.ClinicaId) && e.Severidade == SeveridadeEvento.Critico && e.LidoEm == null)
            .GroupBy(e => e.ClinicaId)
            .Select(g => new { ClinicaId = g.Key, Total = g.Count() })
            .ToDictionaryAsync(x => x.ClinicaId, x => x.Total, ct);

        var primeiras = await db.Clinicas.IgnoreQueryFilters().AsNoTracking().Where(c => ids.Contains(c.Id))
            .Select(c => new
            {
                c.Id,
                Em = db.Mensagens.IgnoreQueryFilters().Where(m => m.ClinicaId == c.Id && m.EnviadaEm != null
                        // O que saiu para o número da consulta de teste não é a clínica usando.
                        && (c.TelefoneDeTeste == null || !db.Conversas.Any(v => v.Id == m.ConversaId && v.TelefoneChave == c.TelefoneDeTeste)))
                    .OrderBy(m => m.EnviadaEm).Select(m => m.EnviadaEm).FirstOrDefault()
            })
            .ToDictionaryAsync(x => x.Id, x => x.Em, ct);

        var andamentos = await LeituraDaImplantacao.DasClinicasAsync(db, ids, ct);
        var planosDasClinicas = await planos.ResumosAsync(ids, ct);
        var direitos = await (from a in db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking()
                              join p in db.Planos.AsNoTracking() on a.PlanoId equals p.Id
                              where ids.Contains(a.ClinicaId)
                              select new { a.ClinicaId, p.LimiteConexoes, p.WhatsappOficial })
            .ToDictionaryAsync(x => x.ClinicaId, ct);

        return clinicas.Select(c =>
        {
            usuarios.TryGetValue(c.Id, out var u);
            conexoes.TryGetValue(c.Id, out var x);
            direitos.TryGetValue(c.Id, out var d);
            var doPlano = d?.LimiteConexoes ?? Clinica.LimiteConexoesPadrao;
            return new ClinicaDoOperador(c.Id, c.Nome, c.Slug, !c.Ativa, Hora(c.BloqueadaEm, c.FusoHorario), c.MotivoBloqueio,
                Hora(c.CriadoEm, c.FusoHorario)!, u?.Ativos ?? 0, u?.Pendentes ?? 0, Hora(u?.Ultimo, c.FusoHorario),
                new WhatsappDaClinicaOperador(x?.Total ?? 0, x?.Conectados ?? 0, c.LimiteConexoes ?? doPlano,
                    c.WhatsappOficialLiberado || d?.WhatsappOficial == true, alertas.GetValueOrDefault(c.Id),
                    doPlano, c.LimiteConexoes is not null, d?.WhatsappOficial == true, c.WhatsappOficialLiberado),
                planosDasClinicas.GetValueOrDefault(c.Id),
                Ativacao(c, u?.Ativos ?? 0, x?.Primeira, primeiras.GetValueOrDefault(c.Id), planosDasClinicas.GetValueOrDefault(c.Id)),
                c.Demonstracao, c.Tipo is { } t ? ModelosDeClinica.Nome(t) : null, Implantacao(c, u?.Ativos ?? 0, andamentos[c.Id]));
        }).ToList();
    }

    /// <summary>O primeiro passo que falta. Antes de alguém entrar, o que falta é o dono aceitar o convite.</summary>
    private ImplantacaoDaClinica Implantacao(Clinica c, int pessoas, AndamentoDaImplantacao a)
    {
        var passo = a.Concluido ? null : pessoas == 0 ? "Entrada do dono" : a.Obrigatorios.First(p => !p.Feito).Nome;
        int? dias = passo is null ? null : DiasEntre(a.UltimoAvanco, Agora, c.FusoHorario);
        var desde = dias switch { null => "", 0 => "desde hoje", 1 => "há 1 dia", _ => $"há {dias} dias" };
        var texto = passo is null ? "Concluída" : pessoas == 0 ? $"O dono ainda não entrou, {desde}" : $"Parou em {passo}, {desde}";
        return new ImplantacaoDaClinica(a.Obrigatorios.Count(p => p.Feito), a.Obrigatorios.Count(), passo, dias, a.Passos, texto);
    }

    /// <summary>Dias no calendário da clínica.</summary>
    private static int DiasEntre(DateTime de, DateTime ate, string fuso)
    {
        DateOnly Dia(DateTime utc) => DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(utc, fuso));
        return Math.Max(0, Dia(ate).DayNumber - Dia(de).DayNumber);
    }

    /// <summary>Os passos, em ordem: alguém entrou, um número conectou, uma mensagem saiu. Quem já enviou
    /// está ativa mesmo que tenha apagado o número depois. Dias contados no calendário da clínica.</summary>
    private AtivacaoDaClinica Ativacao(Clinica c, int pessoas, DateTime? conectou, DateTime? enviou, PlanoDaClinicaResumo? plano)
    {
        int Dias(DateTime de, DateTime ate) => DiasEntre(de, ate, c.FusoHorario);
        var (etapa, desde) = enviou is not null ? ("ativa", (DateTime?)null)
            : conectou is not null ? ("mensagem", conectou)
            : pessoas == 0 ? ("convite", c.CriadoEm) : ("whatsapp", c.CriadoEm);

        var atencao = new List<string>();
        if (c.Ativa && !c.Demonstracao)
        {
            if (etapa != "ativa") atencao.Add(etapa);
            if (plano?.Estado == "piloto_vencido") atencao.Add("piloto_encerrado");
            else if (plano is { Estado: "piloto", Avisar: true }) atencao.Add("piloto_terminando");
        }
        return new AtivacaoDaClinica(etapa, desde is { } d ? Dias(d, Agora) : null, Hora(enviou, c.FusoHorario),
            enviou is { } e ? Dias(c.CriadoEm, e) : null, atencao);
    }

    private static string? Hora(DateTime? utc, string fuso) =>
        utc is { } u ? HorarioDaClinica.ParaLocal(u, fuso).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;
}
