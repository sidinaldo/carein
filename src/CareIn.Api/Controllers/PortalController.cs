using System.Security.Claims;
using CareIn.Api.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>O portal público de agendamento (Fase 3). Sem login, com limite por IP. A clínica vem do
/// slug; um token que venha junto (a recepcionista testando o portal no mesmo navegador) é
/// DESCARTADO antes de chegar ao serviço — senão o filtro global seria o da clínica do token.</summary>
[ApiController]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfig.PolPortal)]
[Route("api/portal/{slug}")]
public sealed class PortalController(IServicoPortal portal) : ControllerBase, IActionFilter
{
    [HttpGet]
    public Task<PortalDaClinica> Obter(string slug, CancellationToken ct) => portal.ObterAsync(slug, ct);

    [HttpGet("horarios")]
    public Task<HorariosPortal> Horarios(string slug, [FromQuery] string de, [FromQuery] string? ate,
        [FromQuery] long? profissionalId, [FromQuery] long? especialidadeId, CancellationToken ct) =>
        portal.HorariosAsync(slug, de, ate, profissionalId, especialidadeId, ct);

    [HttpPost("marcar")]
    [EnableRateLimiting(RateLimitingConfig.PolPortalMarcar)]
    public Task<MarcacaoPortal> Marcar(string slug, PedidoPortal pedido, CancellationToken ct) => portal.MarcarAsync(slug, pedido, ct);

    /// <summary>O link de remarcação mandado na conversa (bloco 3). POST para o token não ir parar na
    /// URL nem em log.</summary>
    [HttpPost("remarcacao")]
    public Task<RemarcacaoPortal> LerRemarcacao(string slug, TokenRemarcacao t, CancellationToken ct) =>
        portal.LerRemarcacaoAsync(slug, t, ct);

    [HttpPost("remarcacao/confirmar")]
    [EnableRateLimiting(RateLimitingConfig.PolPortalMarcar)]
    public Task<MarcacaoPortal> Remarcar(string slug, PedidoRemarcacaoPortal pedido, CancellationToken ct) =>
        portal.RemarcarAsync(slug, pedido, ct);

    [NonAction]
    public void OnActionExecuting(ActionExecutingContext context) => context.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());

    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }
}
