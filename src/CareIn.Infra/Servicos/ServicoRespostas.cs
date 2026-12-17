using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CareIn.Core;
using CareIn.Core.Confirmacao;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CareIn.Infra.Servicos;

/// <summary>Seção `Painel`: o endereço público do painel, de onde sai o link do portal mandado ao
/// paciente pelo WhatsApp.</summary>
public sealed class OpcoesPainel
{
    public string UrlPublica { get; set; } = "http://localhost:4200";
}

public sealed record DesfechoResposta(EstadoResposta Estado, IntencaoResposta? Intencao, long? ConsultaId)
{
    /// <summary>Resposta a uma oferta da lista de espera: a intenção dela e a oferta.</summary>
    public IntencaoOferta? IntencaoOferta { get; init; }
    public long? OfertaId { get; init; }

    public string? IntencaoTexto => IntencaoOferta?.ToString().ToLowerInvariant() ?? Intencao?.ToString().ToLowerInvariant();
}

/// <summary>===================== O PACIENTE RESPONDEU AO LEMBRETE =====================
///
/// Uma resposta por escopo de DI, com a clínica dela assumida (`ContextoDeFundo`): daqui para baixo
/// é a mesma `ServicoConsultas` da recepção — mesma regra de estado, mesma trilha, mesmo aviso ao
/// vivo para a agenda — com o canal `whatsapp` e sem usuário (foi o paciente).
///
///   • confirmar → consulta confirmada, e a conversa responde com dia, hora e profissional;
///   • cancelar  → consulta cancelada (a vaga volta para a agenda);
///   • remarcar  → link do portal já identificado com a consulta (se o portal estiver ligado); sem
///                 portal, a recepção é quem combina, e a conversa fica esperando por ela;
///   • ambígua   → nada responde: a conversa já está na fila da recepção.
///
/// A consulta é a do lembrete ENVIADO nesta conversa que ainda vai acontecer (a mais próxima).
/// ======================================================================</summary>
public sealed class ServicoRespostas(
    CareInDbContext db, ContextoDeFundo fundo, ServicoConsultas consultas, EnviadorMensagem enviador,
    OpcoesPainel painel, TimeProvider relogio, IAvisosAoVivo avisos, ServicoListaEspera lista, ILogger<ServicoRespostas> log)
{
    public static readonly TimeSpan ValidadeDoLink = TimeSpan.FromDays(7);

    public async Task<DesfechoResposta> TratarAsync(long clinicaId, long mensagemId, long conversaId, CancellationToken ct)
    {
        fundo.Assumir(clinicaId);
        consultas.CanalDoEvento = CanalEvento.Whatsapp;
        var agora = relogio.GetUtcNow().UtcDateTime;

        var msg = await db.Mensagens.AsNoTracking().Where(m => m.Id == mensagemId).Select(m => new { m.Texto, m.GravadaEm })
            .FirstAsync(ct);
        var texto = msg.Texto;

        // A pergunta MAIS RECENTE desta conversa decide o que "1" quer dizer: o lembrete de uma
        // consulta ou a oferta de uma vaga (bloco 4). A oferta vencida ainda escuta por 24h, para o
        // paciente saber que o prazo passou.
        var ultimoLembrete = await (
                from l in db.Lembretes
                join m in db.Mensagens on l.MensagemId equals m.Id
                join c in db.Consultas on l.ConsultaId equals c.Id
                where l.Estado == EstadoLembrete.Enviado && m.ConversaId == conversaId && c.Inicio > agora
                      && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada)
                select (long?)m.Id)
            .MaxAsync(ct);
        var escutaDesde = agora - ServicoListaEspera.EscutaDepoisDoPrazo;
        var oferta = await db.OfertasVaga.AsNoTracking()
            .Where(o => o.ConversaId == conversaId && o.MensagemId != null
                        && (o.Estado == EstadoOferta.Ofertada || (o.Estado == EstadoOferta.Expirada && o.PrazoAte > escutaDesde)))
            .OrderByDescending(o => o.MensagemId).FirstOrDefaultAsync(ct);
        if (oferta is not null && (ultimoLembrete is null || oferta.MensagemId > ultimoLembrete))
            return await TratarOfertaAsync(clinicaId, conversaId, oferta.Id, texto, msg.GravadaEm, ct);

        var alvo = await (
                from l in db.Lembretes
                join m in db.Mensagens on l.MensagemId equals m.Id
                join c in db.Consultas on l.ConsultaId equals c.Id
                where l.Estado == EstadoLembrete.Enviado && m.ConversaId == conversaId && c.Inicio > agora
                      && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada)
                orderby c.Inicio
                select c)
            .AsNoTracking().FirstOrDefaultAsync(ct);
        if (alvo is null) return new DesfechoResposta(EstadoResposta.SemConsulta, null, null);

        var intencao = InterpretadorResposta.Interpretar(texto);
        if (intencao == IntencaoResposta.Ambigua)
            return new DesfechoResposta(EstadoResposta.Ambigua, intencao, alvo.Id);

        var info = await (
                from c in db.Consultas
                join p in db.Profissionais on c.ProfissionalId equals p.Id
                join cli in db.Clinicas on c.ClinicaId equals cli.Id
                where c.Id == alvo.Id
                select new { Profissional = p.Nome, cli.FusoHorario, cli.Slug, cli.PortalAtivo })
            .AsNoTracking().FirstAsync(ct);
        var local = HorarioDaClinica.ParaLocal(alvo.Inicio, info.FusoHorario);
        var quando = $"{local.ToString("dd/MM", CultureInfo.InvariantCulture)} às {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";

        string resposta;
        var recepcaoSegue = false;
        switch (intencao)
        {
            case IntencaoResposta.Confirmar:
                if (alvo.Estado == EstadoConsulta.Agendada)
                    await consultas.MudarEstadoAsync(alvo.Id, new MudancaDeEstado("confirmada", "Respondeu ao lembrete."), ct);
                resposta = $"Consulta confirmada: {quando}, com {info.Profissional}. Até lá!";
                break;
            case IntencaoResposta.Cancelar:
                await consultas.MudarEstadoAsync(alvo.Id, new MudancaDeEstado("cancelada", "Respondeu ao lembrete."), ct);
                resposta = $"Pronto, a consulta de {quando} com {info.Profissional} foi cancelada. Se quiser marcar outro horário, é só escrever aqui.";
                break;
            default:
                if (info.PortalAtivo)
                {
                    var link = await NovoLinkAsync(clinicaId, alvo.Id, alvo.Inicio, info.Slug, agora, ct);
                    resposta = $"Para escolher o novo horário, use este link: {link}\nA consulta de {quando} continua marcada até você escolher outro.";
                }
                else
                {
                    resposta = "Certo! A recepção vai falar com você aqui para combinar o novo horário.";
                    recepcaoSegue = true;
                }
                break;
        }

        await ResponderAsync(clinicaId, conversaId, resposta, ct);
        if (!recepcaoSegue)
            await db.Conversas.Where(c => c.Id == conversaId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.AguardandoDesde, (DateTime?)null), ct);
        await avisos.ConversasMudaramAsync(clinicaId);
        log.LogInformation("Resposta ao lembrete: {Intencao} (consulta {ConsultaId}).", intencao, alvo.Id);
        return new DesfechoResposta(EstadoResposta.Tratada, intencao, alvo.Id);
    }

    private async Task<DesfechoResposta> TratarOfertaAsync(long clinicaId, long conversaId, long ofertaId, string? texto,
        DateTime recebidaEm, CancellationToken ct)
    {
        var intencao = InterpretadorOferta.Interpretar(texto);
        if (intencao == IntencaoOferta.Ambigua)
            return new DesfechoResposta(EstadoResposta.Ambigua, null, null) { IntencaoOferta = intencao, OfertaId = ofertaId };
        var desfecho = await lista.ResponderAsync(ofertaId, intencao, recebidaEm, ct);
        await ResponderAsync(clinicaId, conversaId, desfecho.Resposta, ct);
        await db.Conversas.Where(c => c.Id == conversaId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.AguardandoDesde, (DateTime?)null), ct);
        await avisos.ConversasMudaramAsync(clinicaId);
        log.LogInformation("Resposta à oferta {OfertaId}: {Intencao}.", ofertaId, intencao);
        return new DesfechoResposta(EstadoResposta.Tratada, null, desfecho.ConsultaId) { IntencaoOferta = intencao, OfertaId = ofertaId };
    }

    /// <summary>A resposta à mensagem que o paciente acabou de mandar: a janela de 24h está aberta,
    /// então sai como texto livre nos dois canais (a automática decide e registra do mesmo jeito).</summary>
    private async Task ResponderAsync(long clinicaId, long conversaId, string texto, CancellationToken ct)
    {
        var conversa = await (
                from c in db.Conversas
                join x in db.Conexoes on c.ConexaoId equals x.Id
                where c.Id == conversaId
                select new { c.Id, c.Telefone, c.WaId, c.UltimaEntradaEm, x.Canal, ConexaoId = x.Id, x.InstanceName })
            .AsNoTracking().FirstAsync(ct);
        var destino = conversa.Canal == CanalWhatsapp.CloudApi && conversa.WaId != null ? conversa.WaId : conversa.Telefone;
        var pedido = new PedidoAutomatico(clinicaId, conversa.ConexaoId, destino, conversa.UltimaEntradaEm, null,
            "a resposta ao paciente", new DadosDoModelo(null, "", null, null));
        var feito = await enviador.EnviarAutomaticaAsync(pedido, conversa.Id, conversa.InstanceName, texto, ct);
        if (!feito.Saiu)
            log.LogWarning("A resposta ao paciente não saiu ({Resultado}); a conversa mostra o motivo.", feito.Resultado);
    }

    /// <summary>Um link novo, de uso único, que vale até a consulta começar (no máximo 7 dias). O token
    /// vai no FRAGMENTO (#r=), que o navegador não manda a servidor nenhum; aqui só fica o hash.</summary>
    private async Task<string> NovoLinkAsync(long clinicaId, long consultaId, DateTime inicio, string slug, DateTime agora,
        CancellationToken ct)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var expira = inicio < agora + ValidadeDoLink ? inicio : agora + ValidadeDoLink;
        db.LinksRemarcacao.Add(new LinkRemarcacao
        {
            ClinicaId = clinicaId, ConsultaId = consultaId, TokenHash = Hash(token), ExpiraEm = expira, CriadoEm = agora
        });
        await db.SaveChangesAsync(ct);
        return $"{painel.UrlPublica.TrimEnd('/')}/agendar/{slug}#r={token}";
    }

    internal static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>===================== A RODADA DAS RESPOSTAS =====================
///
/// Pega UMA resposta pendente por vez com `FOR UPDATE SKIP LOCKED` e segura a trava até gravar o
/// desfecho: duas rodadas nunca tratam a mesma. O trabalho roda num escopo próprio (outra conexão),
/// com a clínica da resposta assumida. Se o processo cair no meio, a transação volta e a resposta
/// continua pendente; tratar de novo é seguro (confirmar o que já está confirmado só responde).
/// ======================================================================</summary>
public sealed class ProcessadorRespostas(
    CareInDbContext db, IServiceScopeFactory escopos, TimeProvider relogio, ILogger<ProcessadorRespostas> log)
{
    public const int Lote = 20;

    private sealed record Pega(long Id, long ClinicaId, long MensagemId, long ConversaId);

    public Task<int> ProcessarLoteAsync(CancellationToken ct) => ProcessarLoteAsync(null, ct);

    public async Task<int> ProcessarLoteAsync(long? soDaClinica, CancellationToken ct)
    {
        var feitas = 0;
        while (feitas < Lote && await UmaAsync(soDaClinica, ct)) feitas++;
        return feitas;
    }

    private async Task<bool> UmaAsync(long? soDaClinica, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = (await db.Database.SqlQuery<Pega>($"""
            SELECT id AS "Id", clinica_id AS "ClinicaId", mensagem_id AS "MensagemId", conversa_id AS "ConversaId"
            FROM respostas_paciente
            WHERE estado = 'pendente' AND ({soDaClinica}::bigint IS NULL OR clinica_id = {soDaClinica})
            ORDER BY id
            LIMIT 1
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct)).FirstOrDefault();
        if (p is null) return false;

        DesfechoResposta desfecho;
        try
        {
            using var escopo = escopos.CreateScope();
            desfecho = await escopo.ServiceProvider.GetRequiredService<ServicoRespostas>()
                .TratarAsync(p.ClinicaId, p.MensagemId, p.ConversaId, ct);
        }
        catch (Exception ex) when (ex is RegraDeNegocioException or NaoEncontradoException)
        {
            // A consulta mudou no meio (a recepção cancelou ao mesmo tempo): a recepção resolve.
            log.LogInformation("Resposta {Id}: {Erro}. Fica com a recepção.", p.Id, ex.Message);
            desfecho = new DesfechoResposta(EstadoResposta.Ambigua, null, null);
        }

        var agora = relogio.GetUtcNow().UtcDateTime;
        var intencao = desfecho.IntencaoTexto;
        await db.RespostasPaciente.IgnoreQueryFilters()
            .Where(r => r.Id == p.Id && r.ClinicaId == p.ClinicaId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Estado, desfecho.Estado)
                .SetProperty(r => r.Intencao, intencao)
                .SetProperty(r => r.ConsultaId, desfecho.ConsultaId)
                .SetProperty(r => r.OfertaId, desfecho.OfertaId)
                .SetProperty(r => r.TratadoEm, agora), ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
