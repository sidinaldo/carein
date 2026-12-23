using CareIn.Core;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Whatsapp;

namespace CareIn.Infra.Evolution;

/// <summary>Recebe os eventos do webhook da Evolution e os traduz para o domínio do CareIn.
///
/// ================== SEM CLÍNICA NO CONTEXTO ==================
/// Roda FORA de requisição autenticada (a Evolution não se autentica como usuário), então a clínica
/// do contexto vale 0 e o filtro global faria TODA consulta voltar vazia em silêncio. Por isso cada
/// acesso aqui usa `IgnoreQueryFilters()` MAIS filtro explícito pela clínica DA CONEXÃO. A única
/// exceção é a busca da conexão por `instance_name` — chave global por construção, e justamente
/// como a clínica é descoberta.
/// =============================================================
///
/// Copiado do Nexora com cirurgia: o parse, a deduplicação, o status e a edição ficaram; o destino
/// deixou de ser contato/lead de CRM e passou a ser a conversa do paciente (`RecepcaoMensagem`).
/// Mídia não é baixada nesta fase: a mensagem guarda o tipo, o nome e a legenda.</summary>
public class ProcessadorEventoEvolution(
    CareInDbContext db,
    IClienteWhatsApp whatsapp,
    TimeProvider relogio,
    ILogger<ProcessadorEventoEvolution> log,
    IAvisosAoVivo? avisos = null) : IProcessadorWebhookEvolution
{
    private RecepcaoMensagem? recepcao;
    private RecepcaoMensagem Recepcao => recepcao ??= new RecepcaoMensagem(db, relogio, log);

    /// <summary>===================== SÓ O QUE É DEFINITIVO RESPONDE "OK" =====================
    /// Engole só o que reenviar não muda: payload que não é JSON e recusa de regra de negócio. O resto
    /// vai para o log e SOBE — o webhook responde 500 e a Evolution reenvia (até 10 vezes, em uns 20
    /// minutos). Reenviar não duplica: `uq_mensagens_wa_id` descarta a mesma mensagem de novo.
    /// ===============================================================================</summary>
    public async Task ProcessarAsync(string payloadJson, CancellationToken ct)
    {
        try
        {
            var evento = JsonSerializer.Deserialize<EventoEvolution>(payloadJson);
            if (evento is not null)
                await ProcessarAsync(evento, payloadJson, ct);
        }
        catch (Exception ex) when (ex is JsonException or RegraDeNegocioException)
        {
            // Sem o payload no log: é conversa de paciente.
            log.LogError(ex, "Webhook da Evolution descartado: o payload não serve.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Falha ao processar webhook da Evolution; ela vai reenviar.");
            throw;
        }
    }

    private async Task ProcessarAsync(EventoEvolution ev, string payloadCru, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ev.Instance)) return;

        // A CLÍNICA SAI DAQUI. instance_name é único globalmente (uq_conexoes_instance).
        var conexao = await db.Conexoes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.InstanceName == ev.Instance && c.Canal == CanalWhatsapp.Evolution, ct);

        if (conexao is null)
        {
            log.LogWarning("Webhook da instância desconhecida '{Instance}' — ignorado.", ev.Instance);
            return;
        }

        switch (ev.Evento?.ToLowerInvariant())
        {
            case "messages.upsert":
                await ProcessarMensagemAsync(conexao, ev, payloadCru, ct);
                await (avisos?.ConversasMudaramAsync(conexao.ClinicaId) ?? Task.CompletedTask);
                break;
            case "messages.update":
                await ProcessarAckAsync(conexao, ev, ct);
                await (avisos?.ConversasMudaramAsync(conexao.ClinicaId) ?? Task.CompletedTask);
                break;
            case "connection.update":
                await ProcessarConexaoAsync(conexao, ev, ct);
                break;
            default:
                // qrcode.updated etc.: a tela do QR (bloco 4) consulta a Evolution direto.
                break;
        }
    }

    // ==================================================================== conexão
    /// <summary>connection.update: o WhatsApp conectou ou caiu. Ao CONECTAR descobre o número real e o
    /// perfil; ao CAIR marca desconectado — o freio do envio. A rajada da queda ("close",
    /// "connecting", "connecting") só grava o que muda.</summary>
    private async Task ProcessarConexaoAsync(Conexao conexao, EventoEvolution ev, CancellationToken ct)
    {
        var state = ev.Data?.State?.ToLowerInvariant();
        if (state is null) return;

        var agora = relogio.GetUtcNow().UtcDateTime;

        if (state == "open")
        {
            var detalhes = await whatsapp.ObterDetalhesInstanciaAsync(conexao.InstanceName, ct);

            var numero = detalhes?.OwnerJid is { Length: > 0 } jid
                ? CanonicalizadorTelefone.Canonicalizar(jid.Split('@')[0])
                : conexao.Numero;

            // TROCA DE CHIP: não bloqueia (não há usuário no laço); guarda o anterior para a tela avisar.
            if (!string.IsNullOrEmpty(conexao.Numero) && !string.IsNullOrEmpty(numero) && conexao.Numero != numero)
            {
                conexao.NumeroAnterior = conexao.Numero;
                log.LogWarning("Conexão {Id} da clínica {Clinica} conectou outro número.", conexao.Id, conexao.ClinicaId);
            }

            if (!string.IsNullOrEmpty(numero)) conexao.Numero = numero;
            if (detalhes?.PerfilNome is not null) conexao.PerfilNome = detalhes.PerfilNome;
            if (detalhes?.PerfilFotoUrl is not null) conexao.PerfilFotoUrl = detalhes.PerfilFotoUrl;
            conexao.Status = StatusConexao.Conectado;
            conexao.ConectadoEm = agora;
            log.LogInformation("Conexão {Id} da clínica {Clinica} conectada.", conexao.Id, conexao.ClinicaId);
        }
        else
        {
            var novo = state == "connecting" ? StatusConexao.Conectando : StatusConexao.Desconectado;
            if (conexao.Status == novo) return;

            conexao.Status = novo;
            if (novo == StatusConexao.Desconectado) conexao.DesconectadoEm = agora;
            log.LogInformation("Conexão {Id} da clínica {Clinica} caiu (state={State}).", conexao.Id, conexao.ClinicaId, state);
        }

        conexao.StatusEm = agora;
        conexao.ConferidoEm = agora;
        conexao.ProblemaConferencia = null;
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== mensagem
    private async Task ProcessarMensagemAsync(Conexao conexao, EventoEvolution ev, string payloadCru, CancellationToken ct)
    {
        var key = ev.Data?.Key;
        if (key?.Id is null || key.RemoteJid is null) return;

        // Grupo e lista de transmissão não são atendimento um-a-um.
        if (key.RemoteJid.Contains("@g.us") || key.RemoteJid.Contains("broadcast")) return;

        var quando = ev.Data?.MessageTimestamp is { } ts
            ? DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime
            : relogio.GetUtcNow().UtcDateTime;

        // A EDIÇÃO MUDA A ORIGINAL, E SÓ ISSO: não é o paciente escrevendo de novo.
        if (ev.Data?.MessageType == EdicaoMensagem.Tipo && EdicaoMensagem.Ler(payloadCru) is { } edicao)
        {
            await AplicarEdicaoAsync(conexao, edicao, key, quando, ct);
            return;
        }

        // Reação, revogação, distribuição de chave: não são conteúdo. Um 👍 não pode acender espera.
        if (ConteudoLegivel.EhRuido(ev.Data?.MessageType))
        {
            log.LogDebug("Evento {Tipo} ignorado: não é conteúdo de conversa.", ev.Data!.MessageType);
            return;
        }

        // O JID com LID (`...@lid`) não é telefone: sem o número, não há conversa para ligar. Decisão do
        // Muse (Fase 1): ignorar com log e CONTAR na conexão, para revisitar se aparecer em clínica real.
        if (key.RemoteJid.EndsWith("@lid", StringComparison.OrdinalIgnoreCase))
        {
            log.LogWarning("Mensagem da conexão {Conexao} (clínica {Clinica}) chegou só com o LID do remetente — ignorada.",
                conexao.Id, conexao.ClinicaId);
            var agora = relogio.GetUtcNow().UtcDateTime;
            await db.Conexoes.IgnoreQueryFilters()
                .Where(c => c.Id == conexao.Id && c.ClinicaId == conexao.ClinicaId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.MensagensSoLid, c => c.MensagensSoLid + 1)
                    .SetProperty(c => c.MensagemSoLidEm, agora), ct);
            return;
        }

        var telefone = CanonicalizadorTelefone.Canonicalizar(key.RemoteJid.Split('@')[0]);
        if (telefone.Length == 0) return;

        var texto = ev.Data?.Message?.Texto ?? ConteudoLegivel.Extrair(payloadCru);

        await Recepcao.ReceberAsync(conexao, new MensagemEntrante(
            WaMessageId: key.Id,
            Telefone: telefone,
            WaId: null,
            Entrada: !key.FromMe,
            Quando: quando,
            Texto: texto,
            NomePerfil: ev.Data?.PushName,
            CitadaWaId: ev.Data?.ContextInfo?.StanzaId,
            TipoParaRotulo: ev.Data?.MessageType ?? "desconhecido",
            PayloadRaw: payloadCru,
            Midia: MidiaDe(ev.Data)), ct);
    }

    /// <summary>O anexo anunciado. Figurinha é `image/webp`: entra como imagem, que é o que ela é.</summary>
    internal static MidiaAnunciada? MidiaDe(DadosEvento? data)
    {
        var msg = data?.Message;
        var tipo = data?.MessageType ?? "";

        TipoMidia? qual =
            msg?.ImageMessage is not null || tipo.Contains("image", StringComparison.OrdinalIgnoreCase)
                || tipo.Contains("sticker", StringComparison.OrdinalIgnoreCase) ? TipoMidia.Imagem
            : msg?.AudioMessage is not null || tipo.Contains("audio", StringComparison.OrdinalIgnoreCase) ? TipoMidia.Audio
            : msg?.VideoMessage is not null || tipo.Contains("video", StringComparison.OrdinalIgnoreCase) ? TipoMidia.Video
            : msg?.DocumentMessage is not null || tipo.Contains("document", StringComparison.OrdinalIgnoreCase) ? TipoMidia.Documento
            : null;

        if (qual is null) return null;
        var midia = msg?.Midia;
        return new MidiaAnunciada(qual.Value, midia?.Mimetype, midia?.FileName);
    }

    // ==================================================================== status
    /// <summary>Confirmação de entrega/leitura. SÓ AVANÇA: um DELIVERY_ACK atrasado não apaga um READ.
    /// O formato medido é o PLANO (`data.keyId`); `data.key.id` também é aceito.</summary>
    private async Task ProcessarAckAsync(Conexao conexao, EventoEvolution ev, CancellationToken ct)
    {
        var waId = ev.Data?.KeyId ?? ev.Data?.Key?.Id;
        var status = ev.Data?.Status;
        if (waId is null || status is null) return;

        var ack = AckDe(status);
        if (ack is null) return;

        if (!await Recepcao.AvancarStatusAsync(conexao, waId, ack.Value, null, ct)) return;

        await GuardarLidAsync(conexao, waId, ev.Data?.RemoteJid ?? ev.Data?.Key?.RemoteJid, ct);
    }

    /// <summary>O LID do paciente, tirado da confirmação de entrega — a única fonte dele. Só escreve
    /// quando muda.</summary>
    private async Task GuardarLidAsync(Conexao conexao, string waId, string? remoteJid, CancellationToken ct)
    {
        if (EdicaoMensagem.LidDe(remoteJid) is not { } lid) return;

        var conversaId = await db.Mensagens.IgnoreQueryFilters()
            .Where(m => m.ClinicaId == conexao.ClinicaId && m.ConexaoId == conexao.Id && m.WaMessageId == waId)
            .Select(m => (long?)m.ConversaId).FirstOrDefaultAsync(ct);
        if (conversaId is null) return;

        await db.Conversas.IgnoreQueryFilters()
            .Where(c => c.Id == conversaId && c.ClinicaId == conexao.ClinicaId && c.Lid != lid)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Lid, lid), ct);
    }

    // ==================================================================== edição
    /// <summary>Troca o texto quando consegue abrir a edição; só marca quando não consegue. O antigo
    /// vai para `texto_original`. SÓ AVANÇA: a reentrega e a edição fora de ordem não desfazem a última.</summary>
    private async Task AplicarEdicaoAsync(
        Conexao conexao, EdicaoMensagem.Edicao edicao, ChaveMensagem chave, DateTime quando, CancellationToken ct)
    {
        var original = await db.Mensagens.IgnoreQueryFilters()
            .Where(m => m.ClinicaId == conexao.ClinicaId && m.ConexaoId == conexao.Id && m.WaMessageId == edicao.Alvo)
            .Select(m => new { m.Id, m.ConversaId, m.Direcao, m.CriadoEm, m.EditadaEm, m.PayloadRaw })
            .FirstOrDefaultAsync(ct);

        if (original is null || original.EditadaEm >= quando)
        {
            log.LogDebug("Edição de {WaId} sem efeito: reentrega ou original desconhecida.", edicao.Alvo);
            return;
        }

        var lid = await db.Conversas.IgnoreQueryFilters()
            .Where(c => c.Id == original.ConversaId && c.ClinicaId == conexao.ClinicaId)
            .Select(c => c.Lid).FirstOrDefaultAsync(ct);

        string?[] autores = original.Direcao == DirecaoMensagem.Entrada
            ? [lid, chave.RemoteJid]
            : [conexao.Numero is { } numero ? $"{numero}@s.whatsapp.net" : null];

        var novo = EdicaoMensagem.SegredoDa(original.PayloadRaw) is { } segredo
            ? EdicaoMensagem.Decifrar(edicao, segredo, autores)
            : null;

        var linha = db.Mensagens.IgnoreQueryFilters()
            .Where(m => m.Id == original.Id && m.ClinicaId == conexao.ClinicaId
                     && (m.EditadaEm == null || m.EditadaEm < quando));

        if (novo is null)
        {
            await linha.ExecuteUpdateAsync(s => s.SetProperty(m => m.EditadaEm, quando), ct);
            return;
        }

        var afetadas = await linha.ExecuteUpdateAsync(s => s
            .SetProperty(m => m.TextoOriginal, m => m.TextoOriginal ?? m.Texto)
            .SetProperty(m => m.Texto, novo)
            .SetProperty(m => m.EditadaEm, quando), ct);
        if (afetadas == 0) return;

        // A prévia da lista é o texto da ÚLTIMA mensagem: se for esta, muda junto.
        var previa = RecepcaoMensagem.Previa(novo, null);
        await db.Conversas.IgnoreQueryFilters()
            .Where(c => c.Id == original.ConversaId && c.ClinicaId == conexao.ClinicaId
                     && c.UltimaMensagemEm == original.CriadoEm)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UltimaMensagemPrevia, previa), ct);
    }

    internal static short? AckDe(string status) => status.ToUpperInvariant() switch
    {
        "ERROR" => 0,
        "PENDING" => 1,
        "SERVER_ACK" => 2,
        "DELIVERY_ACK" => 3,
        "READ" => 4,
        "PLAYED" => 4,
        _ => null
    };
}
