using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using CareIn.Api.Seguranca;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Evolution;

namespace CareIn.Api.Controllers;

/// <summary>As portas de entrada dos dois canais. Anônimas (quem chama é a Evolution ou a Meta, não um
/// usuário), com teto de taxa, e cada uma com a sua prova de origem: o segredo do CareIn na
/// Evolution, a assinatura `X-Hub-Signature-256` na Meta.
///
/// O controller NÃO conhece o formato de nenhum dos dois: o corpo vai cru para a Infra, que acha a
/// conexão — e com ela a clínica — explicitamente. O contexto de clínica aqui vale 0.</summary>
[ApiController]
[Route("api/webhook")]
[AllowAnonymous]
public class WebhookController(
    IProcessadorWebhookEvolution evolution,
    IRecepcaoWebhookMeta recepcaoMeta,
    OpcoesEvolution opcoesEvolution,
    ILogger<WebhookController> log) : ControllerBase
{
    /// <summary>Payload que não serve responde 200: reenviar não mudaria nada. Falha de processamento
    /// (banco fora, tempo esgotado) sobe como 500, e a Evolution reenvia — até 10 vezes. Reenviar não
    /// duplica: a mensagem é única pelo id do WhatsApp.</summary>
    [HttpPost("evolution")]
    [EnableRateLimiting(RateLimitingConfig.PolWebhook)]
    [RequestSizeLimit(3 * 1_048_576)]
    public async Task<IActionResult> Evolution(CancellationToken ct)
    {
        if (!RateLimitingConfig.SegredoConfere(RateLimitingConfig.SegredoDoWebhook(Request), opcoesEvolution.SegredoWebhook))
        {
            log.LogWarning("Webhook da Evolution recusado: segredo inválido.");
            return Unauthorized();
        }

        using var leitor = new StreamReader(Request.Body);
        var payload = await leitor.ReadToEndAsync(ct);

        await evolution.ProcessarAsync(payload, ct);
        return Ok();
    }

    /// <summary>O handshake da Meta ao cadastrar a URL: devolve o `challenge` em texto puro quando o
    /// `verify_token` é de uma conexão (ou do app do CareIn).</summary>
    [HttpGet("meta")]
    [EnableRateLimiting(RateLimitingConfig.PolWebhook)]
    public async Task<IActionResult> MetaVerificar(
        [FromQuery(Name = "hub.mode")] string? modo,
        [FromQuery(Name = "hub.verify_token")] string? token,
        [FromQuery(Name = "hub.challenge")] string? desafio,
        CancellationToken ct)
    {
        var resposta = await recepcaoMeta.VerificarAsync(modo, token, desafio, ct);
        if (resposta == null) return StatusCode(StatusCodes.Status403Forbidden);
        return Content(resposta, "text/plain");
    }

    /// <summary>As entregas da Meta. Lê os BYTES crus — a assinatura é sobre eles — e responde rápido:
    /// aceitar é só gravar na fila; o processamento é em segundo plano. Teto de 3 MB, o da Meta (o
    /// pedaço do histórico do app passa de 1 MB).</summary>
    [HttpPost("meta")]
    [EnableRateLimiting(RateLimitingConfig.PolWebhook)]
    [RequestSizeLimit(3 * 1_048_576)]
    public async Task<IActionResult> MetaReceber(CancellationToken ct)
    {
        using var memoria = new MemoryStream();
        await Request.Body.CopyToAsync(memoria, ct);

        var assinatura = Request.Headers["X-Hub-Signature-256"].FirstOrDefault();
        var resultado = await recepcaoMeta.AceitarAsync(memoria.ToArray(), assinatura, ct);

        if (resultado == ResultadoWebhookMeta.AssinaturaInvalida) return Unauthorized();
        return Ok();
    }
}
