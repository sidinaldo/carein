using System.Text.Json;
using CareIn.Api.Seguranca;
using CareIn.Core.Planos;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>O plano da clínica, para o dono: o que ele dá, até quando vale, e pagar (quando a cobrança
/// estiver ligada). ⚠️ Nenhuma rota recebe preço: o valor sai do catálogo, no servidor.</summary>
[ApiController]
[Route("api/plano")]
[Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
public sealed class PlanoController(IServicoPlanos planos) : ControllerBase
{
    [HttpGet]
    public Task<PlanoDaClinicaDto> Obter(CancellationToken ct) => planos.DaClinicaAsync(ct);

    [HttpPost("cobrancas")]
    public async Task<ActionResult<CobrancaDto>> Cobrar(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return await planos.NovaCobrancaAsync(RateLimitingConfig.Ip(HttpContext), ct);
    }
}

/// <summary>O catálogo de planos e o plano de cada clínica, para o operador SoftIO (mesma chave
/// `X-Chave-Admin` da tela /operador; leituras no balde de leitura, escritas no `PolAdmin`).</summary>
[ApiController]
[Route("api/admin/operador")]
[AllowAnonymous]
public sealed class OperadorPlanosController(
    IServicoPlanos planos, OpcoesCadastro opcoes, ILogger<OperadorPlanosController> log) : ControllerBase
{
    [HttpGet("planos")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<IReadOnlyList<PlanoDto>>> Listar(
        [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return Ok(await planos.ListarPlanosAsync(ct));
    }

    [HttpPost("planos")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<PlanoDto>> Criar(
        DadosPlano dados, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return StatusCode(StatusCodes.Status201Created, await planos.CriarPlanoAsync(dados, ct));
    }

    [HttpPut("planos/{id:long}")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<PlanoDto>> Alterar(
        long id, DadosPlano dados, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await planos.AlterarPlanoAsync(id, dados, ct);
    }

    [HttpPut("clinicas/{id:long}/plano")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<PlanoDaClinicaResumo>> DefinirDaClinica(
        long id, DefinicaoPlanoDaClinica definicao, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await planos.DefinirPlanoDaClinicaAsync(id, definicao, RateLimitingConfig.Ip(HttpContext), ct);
    }

    private ActionResult? Barrar(string? chave)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return null;
        log.LogWarning("Chave de operador recusada: ip={Ip} rota={Rota}",
            RateLimitingConfig.Ip(HttpContext), HttpContext.Request.Path.Value);
        return Unauthorized(new { erro = "Chave inválida." });
    }
}

/// <summary>===================== O AVISO DE PAGAMENTO DO GATEWAY =====================
///
/// Contrato do CareIn (o adaptador do gateway escolhido traduz para ele): corpo JSON
/// `{ referencia, valorCentavos, situacao, idNoGateway }` e o cabeçalho `X-CareIn-Assinatura:
/// sha256=&lt;hex&gt;` = HMAC-SHA256 dos bytes crus com `Cobranca:SegredoWebhook`.
///
/// Cobrança desligada = a rota "não existe" (404). Assinatura inválida = 401 e nada muda. Referência
/// desconhecida = 404. Valor diferente do cobrado = 422, fica na trilha, e o plano NÃO é liberado.
/// ==============================================================================</summary>
[ApiController]
[Route("api/webhook/cobranca")]
[AllowAnonymous]
public sealed class WebhookCobrancaController(
    IServicoPlanos planos, OpcoesCobranca opcoes, ILogger<WebhookCobrancaController> log) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpPost]
    [EnableRateLimiting(RateLimitingConfig.PolWebhook)]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Receber(CancellationToken ct)
    {
        if (!opcoes.Ligada || string.IsNullOrEmpty(opcoes.SegredoWebhook)) return NotFound();

        using var memoria = new MemoryStream();
        await Request.Body.CopyToAsync(memoria, ct);
        var corpo = memoria.ToArray();
        if (!AssinaturaWebhookCobranca.Confere(corpo, Request.Headers[AssinaturaWebhookCobranca.Cabecalho].FirstOrDefault(), opcoes.SegredoWebhook))
        {
            log.LogWarning("Webhook de cobrança recusado: assinatura inválida.");
            return Unauthorized();
        }

        AvisoDePagamento? aviso;
        try { aviso = JsonSerializer.Deserialize<AvisoDePagamento>(corpo, Json); }
        catch (JsonException) { aviso = null; }
        if (aviso is null || string.IsNullOrWhiteSpace(aviso.Referencia) || string.IsNullOrWhiteSpace(aviso.Situacao))
            return BadRequest(new { erro = "Aviso de pagamento malformado." });

        return await planos.ProcessarPagamentoAsync(aviso, RateLimitingConfig.Ip(HttpContext), ct) switch
        {
            ResultadoPagamento.ReferenciaDesconhecida => NotFound(),
            ResultadoPagamento.ValorDivergente => UnprocessableEntity(new { erro = "O valor pago não confere com a cobrança." }),
            _ => Ok()
        };
    }
}
