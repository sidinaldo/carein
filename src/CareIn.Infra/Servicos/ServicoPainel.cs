using System.Globalization;
using CareIn.Core;
using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== O PAINEL DA RECEPÇÃO =====================
///
/// A FILA DO DIA diz, para cada consulta, em que pé está — e a regra é daqui, não da tela:
///   • confirmou / cancelou / remarcou: o paciente (ou a recepção) já decidiu, com o canal;
///   • nao_respondeu: o lembrete saiu (ou talvez tenha saído) e a consulta segue só agendada, ou o
///     paciente respondeu algo que ninguém entendeu;
///   • sem_lembrete: nada saiu (lembretes desligados, sem WhatsApp, número fora, hora de envio que já
///     passou...);
///   • aguardando_lembrete: ainda vai sair um lembrete, com a hora pela frente;
///   • aguardando_aprovacao: pedido do portal esperando a recepção;
///   • sem_registro: o horário terminou e ninguém disse se o paciente veio (nada se encerra sozinho, e
///     sem isso a consulta não conta como atendida nem como falta);
///   • chegou (na sala de espera) / em_atendimento (chamado) / atendida / faltou.
/// A recepção age em `PrecisaAgir`: sem registro, não respondeu, sem lembrete, pedido esperando.
///
/// O MÉDICO abre em "minhas" e pode ver a clínica inteira. Para quem não agenda, só precisa dele o
/// paciente dele que está na sala ou em atendimento: o resto é com a recepção.
///
/// As MÉTRICAS contam as consultas com início no período: são a matéria-prima da prova do piloto.
/// ======================================================================</summary>
public sealed class ServicoPainel(CareInDbContext db, LeitorDeAgenda leitor, TimeProvider relogio, IContextoClinica contexto) : IServicoPainel
{
    public const int MaxDiasMetricas = 366;
    public const int DiasPadraoMetricas = 30;

    /// <summary>Quanto a hora do lembrete pode ter passado e ele ainda contar como "vai sair": folga
    /// para a rodada de envio, que roda a cada poucos segundos, e para a fila dela.</summary>
    public static readonly TimeSpan FolgaDoLembrete = TimeSpan.FromMinutes(5);

    public static readonly string[] OrdemSituacoes =
    [
        "sem_registro", "nao_respondeu", "sem_lembrete", "aguardando_aprovacao", "aguardando_lembrete", "confirmou", "cancelou", "remarcou",
        "chegou", "em_atendimento", "atendida", "faltou"
    ];

    /// <summary>Quem está na sala ou em atendimento também precisa da recepção (chamar, encerrar).</summary>
    /// <summary>A ação de um toque da fila, com as mesmas regras das rotas (check-in só no dia; chamar
    /// quem está na sala; encerrar quem foi chamado ou ficou esquecido; aprovar pedido do portal;
    /// confirmar quem ainda não confirmou). Chegou vale a partir de 30 min antes do horário.</summary>
    private string? Acao(Consulta c, bool eHoje, DateTime agora, IReadOnlyDictionary<long, string> travadas, bool minha)
    {
        // Chamar e encerrar também são do próprio profissional, como na sala de espera.
        if (!contexto.Pode(Permissao.Agendar) && !(minha && NaSala(c))) return null;
        return c.Estado switch
        {
            EstadoConsulta.Solicitada => "aprovar",
            EstadoConsulta.Aguardando => travadas.ContainsKey(c.ProfissionalId) ? null : "chamar",
            EstadoConsulta.EmAtendimento => "encerrar",
            EstadoConsulta.Agendada or EstadoConsulta.Confirmada when c.Fim <= agora => "registrar",
            EstadoConsulta.Agendada or EstadoConsulta.Confirmada when eHoje && c.Inicio <= agora.AddMinutes(30) => "chegou",
            EstadoConsulta.Agendada when c.Inicio > agora => "confirmar",
            _ => null
        };
    }

    private static bool NaSala(Consulta c) => c.Estado is EstadoConsulta.Aguardando or EstadoConsulta.EmAtendimento;

    private static readonly HashSet<string> PrecisamAgir = ["sem_registro", "nao_respondeu", "sem_lembrete", "aguardando_aprovacao", "chegou", "em_atendimento"];

    /// <summary>As de outros dias não podem esconder a fila de hoje: vêm as mais recentes, com o total.</summary>
    public const int MaxVencidas = 10;
    public const int MaxEsquecidos = ServicoSalaDeEspera.MaxEsquecidos;

    public async Task<FilaDoDiaDto> FilaDoDiaAsync(string? data, string? escopo, CancellationToken ct)
    {
        if (escopo is not (null or "minhas" or "clinica")) throw new RegraDeNegocioException("Escolha minhas consultas ou toda a clínica.");
        var usuario = contexto.UsuarioId;
        var meus = usuario == 0 ? [] : await db.Profissionais.AsNoTracking().Where(p => p.UsuarioId == usuario).Select(p => p.Id).ToListAsync(ct);
        // Só o médico que atende alterna: para a recepção e o dono, "você" é a clínica inteira.
        var alterna = contexto.Papel == PapelUsuario.Medico && meus.Count > 0;
        var soMinhas = alterna && escopo != "clinica";
        var agenda = contexto.Pode(Permissao.Agendar);
        var fuso = await leitor.FusoAsync(ct);
        var agora = relogio.GetUtcNow().UtcDateTime;
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso));
        var dia = data is null ? hoje : Data(data);
        var (iniUtc, fimUtc) = Periodo(dia, dia, fuso);

        var consultas = await (
                from c in db.Consultas
                join p in db.Pacientes on c.PacienteId equals p.Id
                join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                where c.Inicio >= iniUtc && c.Inicio < fimUtc && (!soMinhas || meus.Contains(c.ProfissionalId))
                orderby c.Inicio, prof.Nome, c.Id
                select new { c, Paciente = p.Nome, p.Telefone, Profissional = prof.Nome })
            .AsNoTracking().ToListAsync(ct);
        var ids = consultas.Select(x => x.c.Id).ToList();

        var lembretes = (await db.Lembretes.AsNoTracking().Where(l => ids.Contains(l.ConsultaId)).ToListAsync(ct))
            .ToLookup(l => l.ConsultaId);
        var eventos = (await db.ConsultasEventos.AsNoTracking().Where(e => ids.Contains(e.ConsultaId))
                .OrderBy(e => e.Quando).ThenBy(e => e.Id).ToListAsync(ct))
            .ToLookup(e => e.ConsultaId);
        var ambiguas = (await db.RespostasPaciente.AsNoTracking()
                .Where(r => r.ConsultaId != null && ids.Contains(r.ConsultaId.Value) && r.Estado == EstadoResposta.Ambigua)
                .Select(r => r.ConsultaId!.Value).ToListAsync(ct))
            .ToHashSet();
        var remarcadasPara = await db.Consultas.AsNoTracking().Where(c => c.OrigemId != null && ids.Contains(c.OrigemId.Value))
            .Select(c => new { Origem = c.OrigemId!.Value, c.Inicio }).ToDictionaryAsync(x => x.Origem, x => x.Inicio, ct);

        // Trava da chamada: quem espera um profissional ocupado fica sem o "Chamar", e a linha diz por quê.
        var travadas = await leitor.ChamadasTravadasAsync(agora, fuso, ct);
        var itens = consultas.Select(x =>
        {
            var (situacao, detalhe) = Situacao(x.c, lembretes[x.c.Id].ToList(), eventos[x.c.Id].LastOrDefault(),
                ambiguas.Contains(x.c.Id), remarcadasPara.TryGetValue(x.c.Id, out var para) ? para : null, agora, fuso);
            if (x.c.Estado == EstadoConsulta.Aguardando && travadas.TryGetValue(x.c.ProfissionalId, out var atual))
                detalhe = $"{detalhe} O profissional ainda está com {atual}.".TrimStart();
            return new ItemFilaDoDia(x.c.Id, HoraLocal(x.c.Inicio, fuso), HoraLocal(x.c.Fim, fuso), x.c.ProfissionalId, x.Profissional,
                x.c.PacienteId, x.Paciente, x.Telefone is { } t ? CanonicalizadorTelefone.Formatar(t) : null,
                EstadosDaConsulta.Nome(x.c.Estado), situacao, detalhe, PrecisamAgir.Contains(situacao) && (agenda || (meus.Contains(x.c.ProfissionalId) && NaSala(x.c))),
                x.c.Fim <= agora || EstadosDaConsulta.Final(x.c.Estado), Acao(x.c, dia == hoje, agora, travadas, meus.Contains(x.c.ProfissionalId)));
        }).ToList();

        // Esquecidos de outros dias (só na fila de hoje): nada se encerra sozinho, a recepção vê e encerra.
        // Quem não agenda só vê os seus, que é o que consegue encerrar.
        var soMeusEsquecidos = soMinhas || !agenda;
        List<ItemFilaDoDia>? esquecidos = null;
        if (dia == hoje)
            esquecidos = (await (
                    from c in db.Consultas
                    join p in db.Pacientes on c.PacienteId equals p.Id
                    join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                    where c.Inicio < iniUtc && (c.Estado == EstadoConsulta.Aguardando || c.Estado == EstadoConsulta.EmAtendimento)
                        && (!soMeusEsquecidos || meus.Contains(c.ProfissionalId))
                    orderby c.Inicio descending
                    select new { c, Paciente = p.Nome, p.Telefone, Profissional = prof.Nome })
                .AsNoTracking().Take(MaxEsquecidos).ToListAsync(ct))
                .Select(x => new ItemFilaDoDia(x.c.Id, HoraLocal(x.c.Inicio, fuso), HoraLocal(x.c.Fim, fuso), x.c.ProfissionalId, x.Profissional,
                    x.c.PacienteId, x.Paciente, x.Telefone is { } t ? CanonicalizadorTelefone.Formatar(t) : null,
                    EstadosDaConsulta.Nome(x.c.Estado), x.c.Estado == EstadoConsulta.EmAtendimento ? "em_atendimento" : "chegou",
                    $"De {Curta(x.c.Inicio, fuso)} e ninguém encerrou.", true, true, Acao(x.c, false, agora, travadas, meus.Contains(x.c.ProfissionalId))))
                .ToList();

        // Vencidas de outros dias: só quem agenda registra, então só ele vê.
        List<ItemFilaDoDia>? vencidas = null;
        var totalVencidas = 0;
        if (dia == hoje && agenda)
        {
            var abertas = db.Consultas.Where(c => c.Inicio < iniUtc && c.Fim <= agora
                && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada));
            vencidas = (await (
                    from c in abertas
                    join p in db.Pacientes on c.PacienteId equals p.Id
                    join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                    orderby c.Inicio descending, c.Id
                    select new { c, Paciente = p.Nome, p.Telefone, Profissional = prof.Nome })
                .AsNoTracking().Take(MaxVencidas).ToListAsync(ct))
                .Select(x => new ItemFilaDoDia(x.c.Id, HoraLocal(x.c.Inicio, fuso), HoraLocal(x.c.Fim, fuso), x.c.ProfissionalId, x.Profissional,
                    x.c.PacienteId, x.Paciente, x.Telefone is { } t ? CanonicalizadorTelefone.Formatar(t) : null,
                    EstadosDaConsulta.Nome(x.c.Estado), "sem_registro", $"De {Curta(x.c.Inicio, fuso)}. O paciente veio?",
                    true, true, Acao(x.c, false, agora, travadas, false)))
                .ToList();
            totalVencidas = vencidas.Count < MaxVencidas ? vencidas.Count : await abertas.CountAsync(ct);
        }

        var resumo = OrdemSituacoes.Select(s => new ContagemSituacao(s, itens.Count(i => i.Situacao == s)))
            .Where(c => c.Quantidade > 0).ToList();
        return new FilaDoDiaDto(dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), resumo, itens, esquecidos,
            alterna ? soMinhas ? "minhas" : "clinica" : null, vencidas, totalVencidas);
    }

    private static (string, string?) Situacao(Consulta c, List<Lembrete> lembretes, ConsultaEvento? ultimo, bool ambigua,
        DateTime? remarcadaPara, DateTime agora, string fuso)
    {
        var canal = ultimo is null ? "" : ultimo.Canal switch
        {
            CanalEvento.Whatsapp => "pelo WhatsApp",
            CanalEvento.Portal => "pela agenda online",
            _ => "pela recepção"
        };
        string? Quando() => ultimo is null ? null : $"{canal}, {Curta(ultimo.Quando, fuso)}";

        // Passou da hora: confirmação e lembrete não importam mais, falta dizer se o paciente veio.
        if (c.Estado is EstadoConsulta.Agendada or EstadoConsulta.Confirmada && c.Fim <= agora)
            return ("sem_registro", $"Terminou às {HorarioDaClinica.ParaLocal(c.Fim, fuso):HH:mm}. O paciente veio?");

        switch (c.Estado)
        {
            case EstadoConsulta.Confirmada: return ("confirmou", Quando());
            case EstadoConsulta.Cancelada: return ("cancelou", Quando());
            case EstadoConsulta.Remarcada:
                return ("remarcou", remarcadaPara is { } p ? $"para {Curta(p, fuso)}, {canal}" : Quando());
            case EstadoConsulta.Solicitada: return ("aguardando_aprovacao", "Pedido pela agenda online, esperando a recepção aprovar.");
            case EstadoConsulta.Aguardando:
                return ("chegou", c.ChegouEm is { } ch ? $"Na sala de espera desde {HorarioDaClinica.ParaLocal(ch, fuso):HH:mm}." : null);
            case EstadoConsulta.EmAtendimento:
                return ("em_atendimento", c.ChamadoEm is { } cm ? $"Chamado às {HorarioDaClinica.ParaLocal(cm, fuso):HH:mm}." : null);
            case EstadoConsulta.Atendida: return ("atendida", null);
            case EstadoConsulta.Faltou: return ("faltou", null);
        }

        if (ambigua) return ("nao_respondeu", "Respondeu algo que precisa da recepção: veja a conversa.");
        var saiu = lembretes.Where(l => l.Estado is EstadoLembrete.Enviado or EstadoLembrete.Incerto)
            .OrderByDescending(l => l.AtualizadoEm).FirstOrDefault();
        if (saiu is not null)
            return ("nao_respondeu", $"Lembrete {(saiu.Tipo == TipoLembrete.D1 ? "da véspera" : "de 2 horas")} enviado {Curta(saiu.AtualizadoEm, fuso)}, sem resposta.");
        // Um lembrete que não saiu (sem WhatsApp, número fora, opt-out) já pede a recepção, mesmo
        // que o outro ainda esteja para sair.
        var naoSaiu = lembretes.Where(l => l.Estado is EstadoLembrete.Descartado or EstadoLembrete.Falhou)
            .OrderByDescending(l => l.AtualizadoEm).FirstOrDefault();
        if (naoSaiu is not null) return ("sem_lembrete", naoSaiu.Motivo is { } m ? $"O lembrete não saiu: {m}" : "O lembrete não saiu.");
        var vaiSair = lembretes.Where(l => l.Estado is EstadoLembrete.Pendente or EstadoLembrete.Enviando)
            .OrderBy(l => l.ProximaTentativaEm).FirstOrDefault();
        if (vaiSair is null) return ("sem_lembrete", null);
        // A hora passou e nada saiu (envio desligado ou parado): prometer que "vai sair" deixaria a
        // recepção esperando um lembrete que o paciente não recebeu.
        return vaiSair.ProximaTentativaEm < agora - FolgaDoLembrete
            ? ("sem_lembrete", $"O lembrete era para sair {Curta(vaiSair.ProximaTentativaEm, fuso)} e ainda não saiu.")
            : ("aguardando_lembrete", $"Lembrete sai {Curta(vaiSair.ProximaTentativaEm, fuso)}.");
    }

    public async Task<MetricasDto> MetricasAsync(string? de, string? ate, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(relogio.GetUtcNow().UtcDateTime, fuso));
        var fim = ate is null ? hoje : Data(ate);
        var inicio = de is null ? fim.AddDays(-(DiasPadraoMetricas - 1)) : Data(de);
        if (fim < inicio) throw new RegraDeNegocioException("O fim do período vem antes do início.");
        if (fim.DayNumber - inicio.DayNumber >= MaxDiasMetricas)
            throw new RegraDeNegocioException($"No máximo {MaxDiasMetricas} dias por vez.");
        var (iniUtc, fimUtc) = Periodo(inicio, fim, fuso);

        // A consulta de teste da implantação não é resultado da clínica.
        var noPeriodo = db.Consultas.Where(c => c.Inicio >= iniUtc && c.Inicio < fimUtc && !db.Pacientes.Any(p => p.Id == c.PacienteId && p.Teste));
        // A consulta remarcada não conta duas vezes: vale a nova. O pedido do portal recusado nunca foi consulta.
        var recusados = db.ConsultasEventos.Where(e => e.De == EstadoConsulta.Solicitada && e.Para == EstadoConsulta.Cancelada)
            .Select(e => e.ConsultaId);
        var consultas = await noPeriodo.CountAsync(c => c.Estado != EstadoConsulta.Remarcada && c.Estado != EstadoConsulta.Solicitada
                                                        && !recusados.Contains(c.Id), ct);

        var eventos = db.ConsultasEventos.Where(e => noPeriodo.Any(c => c.Id == e.ConsultaId));
        var confirmadas = eventos.Where(e => e.Para == EstadoConsulta.Confirmada);
        var confirmacoes = await confirmadas.Select(e => e.ConsultaId).Distinct().CountAsync(ct);
        var confirmacoesPaciente = await confirmadas.Where(e => e.Canal != CanalEvento.Recepcao).Select(e => e.ConsultaId).Distinct().CountAsync(ct);

        var canceladas = eventos.Where(e => e.Para == EstadoConsulta.Cancelada && e.De != EstadoConsulta.Solicitada);
        var cancelamentos = await canceladas.CountAsync(ct);
        var cancelamentosPaciente = await canceladas.CountAsync(e => e.Canal != CanalEvento.Recepcao, ct);
        var remarcacoes = await noPeriodo.CountAsync(c => c.Estado == EstadoConsulta.Remarcada, ct);
        var atendidas = await noPeriodo.CountAsync(c => c.Estado == EstadoConsulta.Atendida, ct);
        var faltas = await noPeriodo.CountAsync(c => c.Estado == EstadoConsulta.Faltou, ct);

        var vagas = db.Vagas.Where(v => v.Inicio >= iniUtc && v.Inicio < fimUtc);
        var vagasAbertas = await vagas.CountAsync(ct);
        var reaproveitadas = await vagas.CountAsync(v => v.Estado == EstadoVaga.Preenchida, ct);

        var lembretes = db.Lembretes.Where(l => noPeriodo.Any(c => c.Id == l.ConsultaId));
        var enviados = await lembretes.CountAsync(l => l.Estado == EstadoLembrete.Enviado, ct);
        // Descartado porque a consulta saiu da agenda não é lembrete que faltou.
        var naoSairam = await lembretes.CountAsync(l => (l.Estado == EstadoLembrete.Falhou || l.Estado == EstadoLembrete.Descartado)
            && noPeriodo.Any(c => c.Id == l.ConsultaId && c.Estado != EstadoConsulta.Cancelada && c.Estado != EstadoConsulta.Remarcada), ct);

        return new MetricasDto(inicio.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), fim.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            consultas, confirmacoes, confirmacoesPaciente, Taxa(confirmacoes, consultas),
            cancelamentos, cancelamentosPaciente, remarcacoes,
            atendidas, faltas, Taxa(faltas, atendidas + faltas),
            vagasAbertas, reaproveitadas, enviados, naoSairam);
    }

    private static int? Taxa(int parte, int base_) => base_ == 0 ? null : (int)Math.Round(100.0 * parte / base_);

    private static (DateTime, DateTime) Periodo(DateOnly de, DateOnly ate, string fuso) =>
        (HorarioDaClinica.ParaUtc(de.ToDateTime(TimeOnly.MinValue), fuso), HorarioDaClinica.ParaUtc(ate.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso));

    private static string HoraLocal(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    private static string Curta(DateTime utc, string fuso)
    {
        var l = HorarioDaClinica.ParaLocal(utc, fuso);
        return $"{l.ToString("dd/MM", CultureInfo.InvariantCulture)} às {l.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    private static DateOnly Data(string texto) =>
        DateOnly.TryParseExact(texto.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new RegraDeNegocioException("Data inválida. Use AAAA-MM-DD.");
}
