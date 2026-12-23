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

    [HttpPut("documento-cobranca")]
    public Task<PlanoDaClinicaDto> Documento(DocumentoDeCobranca corpo, CancellationToken ct) =>
        planos.DefinirDocumentoCobrancaAsync(corpo.Documento, RateLimitingConfig.Ip(HttpContext), ct);

    /// <summary>Assina o plano pago no gateway (Pix, boleto ou cartão, à escolha na página dele).</summary>
    [HttpPost("assinatura")]
    public async Task<ActionResult<CobrancaDto?>> Assinar(
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] PedidoAssinatura? corpo, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await planos.AssinarAsync(RateLimitingConfig.Ip(HttpContext), ct, corpo?.Periodicidade));
    }

    /// <summary>Simula o cancelamento (acerto do anual, até quando usa). Não muda nada.</summary>
    [HttpGet("cancelamento")]
    public Task<CancelamentoDto> SimularCancelamento(CancellationToken ct) => planos.SimularCancelamentoAsync(ct);

    /// <summary>Cancela a assinatura: sem multa, usa até o fim do pago, nada se apaga.</summary>
    [HttpPost("cancelamento")]
    public Task<CancelamentoDto> Cancelar(CancellationToken ct) => planos.CancelarAsync(RateLimitingConfig.Ip(HttpContext), ct);

    /// <summary>Anual: não renovar ao fim do ano em curso.</summary>
    [HttpDelete("renovacao")]
    public Task<PlanoDaClinicaDto> CancelarRenovacao(CancellationToken ct) =>
        planos.CancelarRenovacaoAsync(RateLimitingConfig.Ip(HttpContext), ct);

    /// <summary>Anual → mensal, no fim do ciclo.</summary>
    [HttpPut("periodicidade")]
    public Task<PlanoDaClinicaDto> Periodicidade(PedidoPeriodicidade corpo, CancellationToken ct) =>
        planos.TrocarPeriodicidadeAsync(corpo.Periodicidade, RateLimitingConfig.Ip(HttpContext), ct);

    /// <summary>Os planos à venda e o pedido em aberto, para a clínica que ainda não assina.</summary>
    [HttpGet("venda")]
    public Task<VendaDePlanosDto> Venda(CancellationToken ct) => planos.VendaAsync(ct);

    /// <summary>"Quero contratar": o pedido vai para o operador. Não muda o plano nem cobra nada.</summary>
    [HttpPost("pedido")]
    public Task<VendaDePlanosDto> Pedir(NovoPedidoDePlano corpo, CancellationToken ct) =>
        planos.PedirPlanoAsync(corpo, RateLimitingConfig.Ip(HttpContext), ct);

    [HttpDelete("pedido")]
    public Task<VendaDePlanosDto> CancelarPedido(CancellationToken ct) =>
        planos.CancelarPedidoAsync(RateLimitingConfig.Ip(HttpContext), ct);

    /// <summary>Planos maiores disponíveis para o upgrade, com a diferença de hoje.</summary>
    [HttpGet("upgrades")]
    public Task<IReadOnlyList<OpcaoUpgradeDto>> Upgrades(CancellationToken ct) => planos.UpgradesAsync(ct);

    /// <summary>Planos menores para agendar o downgrade (vale no fim do período pago).</summary>
    [HttpGet("downgrades")]
    public Task<IReadOnlyList<OpcaoDowngradeDto>> Downgrades(CancellationToken ct) => planos.DowngradesAsync(ct);

    /// <summary>Desfaz o downgrade agendado.</summary>
    [HttpDelete("troca")]
    public Task<PlanoDaClinicaDto> DesfazerTroca(CancellationToken ct) =>
        planos.DesfazerTrocaAgendadaAsync(RateLimitingConfig.Ip(HttpContext), ct);

    /// <summary>Troca de plano: maior vale na hora, com a diferença proporcional; menor fica agendado para o fim do período pago.</summary>
    [HttpPut("troca")]
    public Task<PlanoDaClinicaDto> Trocar(PedidoTrocaDePlano corpo, CancellationToken ct) =>
        planos.TrocarPlanoAsync(corpo.PlanoId, RateLimitingConfig.Ip(HttpContext), ct);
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

    /// <summary>O que muda se este plano for salvo assim. Não grava nada.</summary>
    [HttpPost("planos/{id:long}/previa")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<PreviaDePlano>> PreviaDoPlano(
        long id, DadosPlano dados, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await planos.PreviaDoPlanoAsync(id, dados, ct);
    }

    /// <summary>O que muda se a clínica for para este plano. Não grava nada.</summary>
    [HttpPost("clinicas/{id:long}/plano/previa")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<PreviaDePlano>> PreviaDaClinica(
        long id, DefinicaoPlanoDaClinica definicao, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await planos.PreviaDaClinicaAsync(id, definicao, ct);
    }

    [HttpPut("clinicas/{id:long}/plano")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<PlanoDaClinicaResumo>> DefinirDaClinica(
        long id, DefinicaoPlanoDaClinica definicao, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await planos.DefinirPlanoDaClinicaAsync(id, definicao, RateLimitingConfig.Ip(HttpContext), ct);
    }

    /// <summary>Quanto a clínica passa a pagar com este desconto. Não grava nada.</summary>
    [HttpPost("clinicas/{id:long}/desconto/previa")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<PreviaDeDesconto>> PreviaDoDesconto(
        long id, PedidoDePreviaDeDesconto pedido, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await planos.PreviaDoDescontoAsync(id, pedido, ct);
    }

    /// <summary>Dá um desconto a esta clínica. Só o operador: o dono não tem rota para isto.</summary>
    [HttpPost("clinicas/{id:long}/desconto")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<DescontoDoOperadorDto>> ConcederDesconto(
        long id, NovoDesconto novo, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await planos.ConcederDescontoAsync(id, novo, RateLimitingConfig.Ip(HttpContext), ct);
    }

    [HttpDelete("clinicas/{id:long}/desconto")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<IActionResult> EncerrarDesconto(
        long id, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        await planos.EncerrarDescontoAsync(id, RateLimitingConfig.Ip(HttpContext), ct);
        return NoContent();
    }

    /// <summary>Os pedidos dos donos. Atender = pôr a clínica no plano pedido (`PUT clinicas/{id}/plano`).</summary>
    [HttpGet("pedidos")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<IReadOnlyList<PedidoDoOperadorDto>>> Pedidos(
        [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return Ok(await planos.PedidosAsync(ct));
    }

    [HttpPost("pedidos/{id:long}/recusa")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<IActionResult> RecusarPedido(
        long id, RecusaDePedido corpo, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        await planos.RecusarPedidoAsync(id, corpo.Motivo, RateLimitingConfig.Ip(HttpContext), ct);
        return NoContent();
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

/// <summary>===================== O AVISO DE PAGAMENTO DO ASAAS =====================
///
/// O Asaas não assina o corpo: manda o token cadastrado no webhook, intacto, no cabeçalho
/// `asaas-access-token` (conferido em tempo constante com `Cobranca:SegredoWebhook`). Corpo:
/// `{ id, event, payment: { id, value, externalReference, status } }`. Libera só em
/// PAYMENT_CONFIRMED ou PAYMENT_RECEIVED, e só se `value` for o valor que o SERVIDOR cobrou.
///
/// Cobrança desligada = a rota "não existe" (404). Token inválido = 401 e nada muda. O resto responde
/// 200 — inclusive referência desconhecida e valor divergente, que NÃO liberam e ficam no log e na
/// trilha: o Asaas pausa a fila de webhooks depois de 15 falhas seguidas, e um aviso ruim não pode
/// travar os bons. Entrega repetida não paga duas vezes (a cobrança já está paga).
/// ==============================================================================</summary>
[ApiController]
[Route("api/webhook/cobranca")]
[AllowAnonymous]
public sealed class WebhookCobrancaController(
    IServicoPlanos planos, OpcoesCobranca opcoes, ILogger<WebhookCobrancaController> log) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(RateLimitingConfig.PolWebhook)]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Receber(CancellationToken ct)
    {
        if (!opcoes.Ligada || string.IsNullOrEmpty(opcoes.SegredoWebhook)) return NotFound();
        if (!TokenWebhookCobranca.Confere(Request.Headers[TokenWebhookCobranca.Cabecalho].FirstOrDefault(), opcoes.SegredoWebhook))
        {
            log.LogWarning("Webhook de cobrança recusado: token inválido.");
            return Unauthorized();
        }

        using var memoria = new MemoryStream();
        await Request.Body.CopyToAsync(memoria, ct);
        if (CareIn.Infra.Servicos.WebhookAsaas.Traduzir(memoria.ToArray()) is not { } aviso) return Ok();

        var resultado = await planos.ProcessarPagamentoAsync(aviso, RateLimitingConfig.Ip(HttpContext), ct);
        if (resultado is ResultadoPagamento.ReferenciaDesconhecida or ResultadoPagamento.ValorDivergente)
            log.LogWarning("Webhook de cobrança não liberou: {Resultado}.", resultado);
        return Ok();
    }
}
