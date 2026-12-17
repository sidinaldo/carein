using CareIn.Core;
using System.Security.Cryptography;
using System.Text.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CareIn.Infra.Midia;

/// <summary>===================== O DOWNLOAD DA MÍDIA, FORA DO WEBHOOK =====================
///
/// Decisão do Muse: ASSÍNCRONO. A recepção só anota a linha `midias` (pendente); esta rodada, num
/// serviço de segundo plano, baixa do provedor (a Evolution decodifica a mensagem; a Meta entrega pelo
/// id da mídia, com o token), confere TAMANHO e TIPO PELO CONTEÚDO, grava no armazenamento privado
/// da clínica com o SHA-256 e marca a RETENÇÃO (`ExpiraEm`). A fila é a própria tabela: sobrevive a
/// reinício, ao contrário da fila em memória.
///
/// ⚠️ RODA SEM TENANT: tudo por `IgnoreQueryFilters()`, com a clínica DA LINHA em cada consulta.
///
/// ⚠️ A RESERVA É ATÔMICA: a linha é pega com um UPDATE condicionado à tentativa que se leu, que já
/// empurra a próxima tentativa para frente. Duas rodadas ao mesmo tempo não baixam a mesma mídia, e a
/// rodada que morrer no meio deixa a linha voltar sozinha depois do intervalo.
///
/// Falha volta para a fila com espera crescente (1, 5, 30 min) até `MaxTentativas`, e então fica
/// `falhou` com o motivo. Recusa (tamanho, tipo) é definitiva: baixar de novo daria o mesmo arquivo.
/// ==========================================================================================</summary>
public class BaixadorMidias(
    CareInDbContext db,
    IClienteWhatsApp whatsapp,
    IArmazenamentoMidia armazenamento,
    OpcoesMidia opcoes,
    TimeProvider relogio,
    ILogger<BaixadorMidias> log,
    IAvisosAoVivo? avisos = null)
{
    public const int Lote = 10;

    public const string NaoEntregou = "O WhatsApp não entregou o anexo.";

    private static readonly TimeSpan[] Esperas =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)];

    private static TimeSpan Espera(int tentativa) => Esperas[Math.Clamp(tentativa - 1, 0, Esperas.Length - 1)];

    /// <summary>Uma rodada: quantas mídias foram PEGAS (baixadas, recusadas ou falhas).</summary>
    public async Task<int> ProcessarLoteAsync(CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var candidatas = await db.Midias.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.Estado == EstadoMidia.Pendente && (a.ProximaTentativaEm == null || a.ProximaTentativaEm <= agora))
            .OrderBy(a => a.Id)
            .Select(a => new { a.Id, a.ClinicaId, a.MensagemId, a.Tentativas })
            .Take(Lote)
            .ToListAsync(ct);

        var pegas = 0;
        foreach (var c in candidatas)
        {
            var tentativa = c.Tentativas + 1;
            var reserva = agora + Espera(tentativa);
            var reservou = await db.Midias.IgnoreQueryFilters()
                .Where(a => a.Id == c.Id && a.ClinicaId == c.ClinicaId && a.Estado == EstadoMidia.Pendente
                         && a.Tentativas == c.Tentativas)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Tentativas, tentativa)
                    .SetProperty(a => a.ProximaTentativaEm, reserva), ct);
            if (reservou == 0) continue;

            pegas++;
            try
            {
                await BaixarAsync(c.Id, c.ClinicaId, c.MensagemId, tentativa, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Mídia {Id} (clínica {Clinica}): a tentativa {N} falhou.", c.Id, c.ClinicaId, tentativa);
                await FalharAsync(c.Id, c.ClinicaId, tentativa, "Erro inesperado ao baixar o anexo.", ct);
            }
            // O anexo mudou de estado (baixado, recusado, falhou): a conversa aberta relê.
            await (avisos?.ConversasMudaramAsync(c.ClinicaId) ?? Task.CompletedTask);
        }

        return pegas;
    }

    private async Task BaixarAsync(long id, long clinicaId, long mensagemId, int tentativa, CancellationToken ct)
    {
        var m = await (
                from msg in db.Mensagens.IgnoreQueryFilters()
                join x in db.Conexoes.IgnoreQueryFilters() on msg.ConexaoId equals x.Id
                where msg.Id == mensagemId && msg.ClinicaId == clinicaId && x.ClinicaId == clinicaId
                select new { msg.InstanceName, msg.WaMessageId, msg.PayloadRaw, msg.MidiaMime, x.Canal })
            .AsNoTracking()
            .FirstOrDefaultAsync(ct);
        if (m == null || m.WaMessageId == null || m.PayloadRaw == null)
        {
            await RecusarAsync(id, clinicaId, "A mensagem do anexo não tem o que o WhatsApp precisa para entregá-lo.", ct);
            return;
        }

        MidiaRecebida? midia;
        try
        {
            midia = await whatsapp.ObterMidiaAsync(m.InstanceName, m.WaMessageId, MensagemParaOProvedor(m.Canal, m.PayloadRaw), ct);
        }
        catch (IntegracaoWhatsAppException ex)
        {
            await FalharAsync(id, clinicaId, tentativa, ex.Message, ct);
            return;
        }
        if (midia == null)
        {
            await FalharAsync(id, clinicaId, tentativa, NaoEntregou, ct);
            return;
        }

        byte[] bytes;
        try { bytes = Convert.FromBase64String(midia.Base64); }
        catch (FormatException)
        {
            await FalharAsync(id, clinicaId, tentativa, NaoEntregou, ct);
            return;
        }

        if (!ValidadorMidia.TamanhoOk(bytes.LongLength))
        {
            await RecusarAsync(id, clinicaId, bytes.LongLength == 0 ? NaoEntregou
                : $"O anexo tem {ValidadorMidia.Megas(bytes.LongLength)} MB, acima do limite de "
                + $"{ValidadorMidia.Megas(ValidadorMidia.TamanhoMaximoBytes)} MB.", ct);
            return;
        }

        var tipo = ValidadorMidia.DetectarTipo(bytes, midia.MimeType ?? m.MidiaMime);
        if (tipo == null)
        {
            await RecusarAsync(id, clinicaId, ValidadorMidia.TipoNaoPermitido, ct);
            return;
        }

        var agora = relogio.GetUtcNow().UtcDateTime;
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var chave = await armazenamento.GravarAsync(clinicaId, agora, bytes, ct);
        var expira = agora.AddDays(opcoes.RetencaoDias);

        try
        {
            await db.Midias.IgnoreQueryFilters()
                .Where(a => a.Id == id && a.ClinicaId == clinicaId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Estado, EstadoMidia.Baixada)
                    .SetProperty(a => a.Mime, tipo)
                    .SetProperty(a => a.TamanhoBytes, bytes.LongLength)
                    .SetProperty(a => a.Sha256, sha)
                    .SetProperty(a => a.Chave, chave)
                    .SetProperty(a => a.BaixadaEm, agora)
                    .SetProperty(a => a.ExpiraEm, expira)
                    .SetProperty(a => a.ProximaTentativaEm, (DateTime?)null)
                    .SetProperty(a => a.Erro, (string?)null), CancellationToken.None);
        }
        catch
        {
            // Sem a linha, o arquivo seria órfão: um dado de paciente sem retenção registrada.
            armazenamento.Apagar(clinicaId, chave);
            throw;
        }
    }

    /// <summary>A Evolution quer o nó `data` do webhook (a mensagem com a `mediaKey`); a Meta, a
    /// mensagem como veio (`{tipo}.id`).</summary>
    internal static string MensagemParaOProvedor(CanalWhatsapp canal, string payload)
    {
        if (canal != CanalWhatsapp.Evolution) return payload;
        using var doc = JsonDocument.Parse(payload);
        return doc.RootElement.TryGetProperty("data", out var data) ? data.GetRawText() : payload;
    }

    private Task RecusarAsync(long id, long clinicaId, string motivo, CancellationToken ct) =>
        db.Midias.IgnoreQueryFilters()
            .Where(a => a.Id == id && a.ClinicaId == clinicaId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Estado, EstadoMidia.Recusada)
                .SetProperty(a => a.ProximaTentativaEm, (DateTime?)null)
                .SetProperty(a => a.Erro, Cortar(motivo)), ct);

    private Task FalharAsync(long id, long clinicaId, int tentativa, string motivo, CancellationToken ct)
    {
        var final = tentativa >= opcoes.MaxTentativas;
        var proxima = final ? (DateTime?)null : relogio.GetUtcNow().UtcDateTime + Espera(tentativa);
        return db.Midias.IgnoreQueryFilters()
            .Where(a => a.Id == id && a.ClinicaId == clinicaId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Estado, final ? EstadoMidia.Falhou : EstadoMidia.Pendente)
                .SetProperty(a => a.ProximaTentativaEm, proxima)
                .SetProperty(a => a.Erro, Cortar(motivo)), CancellationToken.None);
    }

    private static string Cortar(string s) => s.Length > 500 ? s[..500] : s;

    // ==================================================================== a retenção
    /// <summary>Tira do disco o que passou da retenção e registra quando. Quantas saíram.</summary>
    public async Task<int> LimparExpiradasAsync(CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var vencidas = await db.Midias.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.Estado == EstadoMidia.Baixada && a.ExpiraEm <= agora)
            .OrderBy(a => a.ExpiraEm)
            .Select(a => new { a.Id, a.ClinicaId, a.Chave })
            .Take(100)
            .ToListAsync(ct);

        foreach (var v in vencidas)
        {
            armazenamento.Apagar(v.ClinicaId, v.Chave!);
            await db.Midias.IgnoreQueryFilters()
                .Where(a => a.Id == v.Id && a.ClinicaId == v.ClinicaId && a.Estado == EstadoMidia.Baixada)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Estado, EstadoMidia.Apagada)
                    .SetProperty(a => a.Chave, (string?)null)
                    .SetProperty(a => a.ApagadaEm, agora), ct);
        }

        if (vencidas.Count > 0) log.LogInformation("Retenção de mídia: {N} arquivo(s) apagado(s).", vencidas.Count);
        return vencidas.Count;
    }
}
