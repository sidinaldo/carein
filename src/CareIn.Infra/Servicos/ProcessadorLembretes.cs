using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== A RODADA DOS LEMBRETES =====================
///
/// Roda fora de requisição, sem clínica no contexto: toda leitura é `IgnoreQueryFilters()` + a
/// clínica do próprio lembrete, e toda escrita leva a clínica explícita.
///
///   1. Quem ficou em `enviando` por mais de 10 minutos (a rodada morreu no meio) vira `incerto`:
///      pode ter chegado, então não sai de novo.
///   2. PEGA os vencidos num só comando, `FOR UPDATE SKIP LOCKED`: marca `enviando` e conta a
///      tentativa ANTES de qualquer chamada ao WhatsApp. Duas rodadas ao mesmo tempo nunca pegam o
///      mesmo lembrete — é o envio único, junto com `uq_lembretes_consulta_tipo`.
///   3. REVALIDA cada um na hora: consulta ainda agendada ou confirmada, não começou, ainda serve,
///      lembretes ligados, paciente com WhatsApp, número escolhido. O que não passa é descartado com
///      o motivo.
///   4. Envia pela automática (`EnviadorMensagem`): QR = texto livre; oficial = janela de 24h ou o
///      template aprovado; sem template, NÃO SAI e a conversa guarda o motivo.
///   5. Falha CERTA volta para a fila com espera crescente, até as tentativas ou a validade
///      acabarem. Falha INCERTA nunca é repetida.
/// ======================================================================</summary>
public sealed class ProcessadorLembretes(
    CareInDbContext db, EnviadorMensagem enviador, TimeProvider relogio, ILogger<ProcessadorLembretes> log)
{
    public const int Lote = 20;
    public static readonly TimeSpan PresoEmEnvio = TimeSpan.FromMinutes(10);

    public const string MotivoPreso =
        "A rodada parou no meio do envio: não dá para saber se o lembrete chegou, e ele não sai de novo.";

    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    private sealed record Pego(long Id, long ClinicaId);

    /// <summary>Uma rodada: quantos lembretes foram pegos (lote cheio = há mais).</summary>
    public Task<int> ProcessarLoteAsync(CancellationToken ct) => ProcessarLoteAsync(null, ct);

    /// <summary>`soDaClinica`: a rodada de uma clínica só (os testes, que dividem o banco).</summary>
    public async Task<int> ProcessarLoteAsync(long? soDaClinica, CancellationToken ct)
    {
        var agora = Agora;
        await RecolherPresosAsync(agora, soDaClinica, ct);

        var pegos = await db.Database.SqlQuery<Pego>($"""
            UPDATE lembretes SET estado = 'enviando', tentativas = tentativas + 1, atualizado_em = {agora}
            WHERE id IN (
                SELECT id FROM lembretes
                WHERE estado = 'pendente' AND proxima_tentativa_em <= {agora}
                  AND ({soDaClinica}::bigint IS NULL OR clinica_id = {soDaClinica})
                ORDER BY proxima_tentativa_em, id
                LIMIT {Lote}
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Id", clinica_id AS "ClinicaId"
            """).ToListAsync(ct);

        foreach (var p in pegos)
        {
            db.ChangeTracker.Clear();
            await ProcessarAsync(p, ct);
        }
        return pegos.Count;
    }

    private Task RecolherPresosAsync(DateTime agora, long? soDaClinica, CancellationToken ct)
    {
        var limite = agora - PresoEmEnvio;
        return db.Lembretes.IgnoreQueryFilters()
            .Where(l => l.Estado == EstadoLembrete.Enviando && l.AtualizadoEm < limite
                        && (soDaClinica == null || l.ClinicaId == soDaClinica))
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Estado, EstadoLembrete.Incerto)
                .SetProperty(l => l.Motivo, MotivoPreso)
                .SetProperty(l => l.AtualizadoEm, agora), ct);
    }

    private async Task ProcessarAsync(Pego p, CancellationToken ct)
    {
        var chamouWhatsapp = false;
        using var _ = log.BeginScope(new Dictionary<string, object> { ["ClinicaId"] = p.ClinicaId, ["LembreteId"] = p.Id });
        try
        {
            var l = await db.Lembretes.IgnoreQueryFilters().AsNoTracking()
                .FirstAsync(x => x.Id == p.Id && x.ClinicaId == p.ClinicaId, ct);
            var dados = await (
                    from c in db.Consultas.IgnoreQueryFilters()
                    join pac in db.Pacientes.IgnoreQueryFilters() on c.PacienteId equals pac.Id
                    join prof in db.Profissionais.IgnoreQueryFilters() on c.ProfissionalId equals prof.Id
                    join cli in db.Clinicas on c.ClinicaId equals cli.Id
                    where c.Id == l.ConsultaId && c.ClinicaId == p.ClinicaId
                          && pac.ClinicaId == p.ClinicaId && prof.ClinicaId == p.ClinicaId
                    select new
                    {
                        c.Estado, c.Inicio, Paciente = pac.Nome, pac.Telefone, pac.AutorizacaoLembrete, Profissional = prof.Nome,
                        Clinica = cli.Nome, cli.FusoHorario, cli.Ativa,
                        AgendaParada = db.ImportacoesAgenda.IgnoreQueryFilters()
                            .Any(i => i.Id == c.ImportacaoAgendaId && i.ClinicaId == p.ClinicaId && i.LiberadaEm == null)
                    })
                .AsNoTracking().FirstAsync(ct);
            var cfg = await db.ConfiguracoesLembretes.IgnoreQueryFilters().AsNoTracking()
                          .FirstOrDefaultAsync(x => x.ClinicaId == p.ClinicaId, ct) ?? new ConfiguracaoLembretes();
            var agora = Agora;

            // ---- revalidação: a consulta de agora, não a de quando o lembrete nasceu.
            if (dados.Estado is not (EstadoConsulta.Agendada or EstadoConsulta.Confirmada))
            {
                await DescartarAsync(p, $"A consulta está {EstadosDaConsulta.Nome(dados.Estado)}.", ct);
                return;
            }
            if (dados.Inicio <= agora)
            {
                await DescartarAsync(p, "A consulta já começou.", ct);
                return;
            }
            if (agora > AgendaDeLembretes.Validade(l.Tipo, dados.Inicio))
            {
                await TerminarAsync(p, EstadoLembrete.Falhou, "Passou da hora em que o lembrete ainda servia.", null, ct);
                return;
            }
            if (!dados.Ativa)
            {
                await DescartarAsync(p, "A clínica está bloqueada no CareIn.", ct);
                return;
            }
            if (!cfg.Ativo)
            {
                await DescartarAsync(p, "Os lembretes da clínica estão desligados.", ct);
                return;
            }
            if (l.Tipo == TipoLembrete.D1 ? !cfg.VesperaAtivo : !cfg.DuasHorasAtivo)
            {
                await DescartarAsync(p, $"A clínica desligou {AgendaDeLembretes.Finalidade(l.Tipo)}.", ct);
                return;
            }
            if (string.IsNullOrEmpty(dados.Telefone))
            {
                await DescartarAsync(p, "O paciente não tem WhatsApp no cadastro.", ct);
                return;
            }
            if (TextosContatos.Impedimento(dados.AutorizacaoLembrete) is { } semAutorizacao)
            {
                await DescartarAsync(p, semAutorizacao, ct);
                return;
            }
            if (dados.AgendaParada)
            {
                await DescartarAsync(p, ImportacaoAgenda.LembreteParado, ct);
                return;
            }

            var conexoes = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.ClinicaId == p.ClinicaId).ToListAsync(ct);
            var conexao = ServicoLembretes.Escolhida(cfg, conexoes);
            if (conexao is null)
            {
                await DescartarAsync(p, "Nenhum número de WhatsApp escolhido para os lembretes.", ct);
                return;
            }
            if (conexao.Status != StatusConexao.Conectado)
            {
                await FalhaCertaAsync(p, l.Tentativas + 1, dados.Inicio, l.Tipo, $"O número {conexao.Nome} não está conectado.", ct);
                return;
            }

            var conversa = await ConversaDoPacienteAsync(db, p.ClinicaId, conexao.Id, dados.Telefone, dados.Paciente, agora, ct);
            var destino = conexao.Canal == CanalWhatsapp.CloudApi && conversa.WaId != null ? conversa.WaId : conversa.Telefone;
            var modelo = new DadosDoModelo(dados.Paciente, dados.Clinica, dados.Profissional,
                HorarioDaClinica.ParaLocal(dados.Inicio, dados.FusoHorario));
            var pedido = new PedidoAutomatico(p.ClinicaId, conexao.Id, destino, conversa.UltimaEntradaEm,
                l.Tipo == TipoLembrete.D1 ? cfg.ModeloVesperaId : cfg.ModeloDuasHorasId,
                AgendaDeLembretes.Finalidade(l.Tipo), modelo);

            chamouWhatsapp = true;
            var feito = await enviador.EnviarAutomaticaAsync(pedido, conversa.Id, conexao.InstanceName,
                AgendaDeLembretes.TextoLivre(l.Tipo, modelo, HorarioDaClinica.ParaLocal(agora, dados.FusoHorario)), ct);

            switch (feito.Resultado)
            {
                case ResultadoEnvio.Enviada:
                    await TerminarAsync(p, EstadoLembrete.Enviado, null, feito.MensagemId, CancellationToken.None);
                    break;
                case ResultadoEnvio.Descartada:
                    await TerminarAsync(p, EstadoLembrete.Descartado, feito.Erro, feito.MensagemId, CancellationToken.None);
                    break;
                case ResultadoEnvio.Incerta:
                    await TerminarAsync(p, EstadoLembrete.Incerto, feito.Erro, feito.MensagemId, CancellationToken.None);
                    break;
                default:
                    await FalhaCertaAsync(p, l.Tentativas + 1, dados.Inicio, l.Tipo, feito.Erro ?? "O WhatsApp recusou.",
                        CancellationToken.None, feito.MensagemId);
                    break;
            }
            log.LogInformation("Lembrete {Tipo}: {Resultado}.", TextosLembrete.Tipo.Texto(l.Tipo), feito.Resultado);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Lembrete {Id}: a rodada falhou.", p.Id);
            db.ChangeTracker.Clear();
            // Antes do WhatsApp, é certo que não saiu: volta para a fila. Depois, pode ter saído.
            if (chamouWhatsapp)
                await TerminarAsync(p, EstadoLembrete.Incerto, EnviadorMensagem.MotivoIncerto, null, CancellationToken.None);
            else
                await VoltarParaFilaAsync(p, AgendaDeLembretes.Espera(1), "Erro inesperado; vai tentar de novo.", null,
                    CancellationToken.None);
        }
    }

    /// <summary>A conversa do paciente nesse número (única por conexão e telefone): a mesma em que a
    /// recepção atende. Se ainda não existe, nasce aqui — o lembrete fica no histórico dela.</summary>
    internal static async Task<Conversa> ConversaDoPacienteAsync(CareInDbContext db, long clinicaId, long conexaoId, string telefoneChave, string nome,
        DateTime agora, CancellationToken ct)
    {
        var existente = await Achar();
        if (existente is not null) return existente;
        var nova = new Conversa
        {
            ClinicaId = clinicaId, ConexaoId = conexaoId, TelefoneChave = telefoneChave, Telefone = telefoneChave,
            NomePerfil = nome.Length > 120 ? nome[..120] : nome, UltimaMensagemEm = agora, CriadoEm = agora
        };
        db.Conversas.Add(nova);
        try
        {
            await db.SaveChangesAsync(ct);
            return nova;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A mensagem do paciente chegou junto e criou a conversa primeiro.
            db.ChangeTracker.Clear();
            return await Achar() ?? throw new InvalidOperationException("Conversa sumiu depois do conflito.");
        }

        Task<Conversa?> Achar() => db.Conversas.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(c => c.ClinicaId == clinicaId && c.ConexaoId == conexaoId && c.TelefoneChave == telefoneChave, ct);
    }

    private Task DescartarAsync(Pego p, string motivo, CancellationToken ct) =>
        TerminarAsync(p, EstadoLembrete.Descartado, motivo, null, ct);

    /// <summary>Falha certa: nada chegou. Tenta de novo depois da espera, se ainda houver tentativa e
    /// a próxima ainda servir; senão, falhou de vez.</summary>
    private Task FalhaCertaAsync(Pego p, int tentativas, DateTime inicioUtc, TipoLembrete tipo, string erro,
        CancellationToken ct, long? mensagemId = null)
    {
        var proxima = Agora + AgendaDeLembretes.Espera(tentativas);
        if (tentativas >= AgendaDeLembretes.MaxTentativas || proxima > AgendaDeLembretes.Validade(tipo, inicioUtc))
            return TerminarAsync(p, EstadoLembrete.Falhou, erro, mensagemId, ct);
        return VoltarParaFilaAsync(p, proxima - Agora, erro, mensagemId, ct);
    }

    private Task VoltarParaFilaAsync(Pego p, TimeSpan espera, string motivo, long? mensagemId, CancellationToken ct)
    {
        var agora = Agora;
        return Linha(p).ExecuteUpdateAsync(s => s
            .SetProperty(l => l.Estado, EstadoLembrete.Pendente)
            .SetProperty(l => l.ProximaTentativaEm, agora + espera)
            .SetProperty(l => l.Motivo, Cortar(motivo))
            .SetProperty(l => l.MensagemId, l => mensagemId ?? l.MensagemId)
            .SetProperty(l => l.AtualizadoEm, agora), ct);
    }

    private Task TerminarAsync(Pego p, EstadoLembrete estado, string? motivo, long? mensagemId, CancellationToken ct)
    {
        var agora = Agora;
        var texto = Cortar(motivo);
        return Linha(p).ExecuteUpdateAsync(s => s
            .SetProperty(l => l.Estado, estado)
            .SetProperty(l => l.Motivo, texto)
            .SetProperty(l => l.MensagemId, l => mensagemId ?? l.MensagemId)
            .SetProperty(l => l.AtualizadoEm, agora), ct);
    }

    /// <summary>Só o lembrete que ESTA rodada pegou (ainda em `enviando`).</summary>
    private IQueryable<Lembrete> Linha(Pego p) => db.Lembretes.IgnoreQueryFilters()
        .Where(l => l.Id == p.Id && l.ClinicaId == p.ClinicaId && l.Estado == EstadoLembrete.Enviando);

    private static string? Cortar(string? s) => s is { Length: > 300 } ? s[..300] : s;
}
