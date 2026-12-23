using System.Security.Claims;
using CareIn.Api.Seguranca;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>A TELA da TV: anônima, com limite por IP. O token vai no CORPO (POST), nunca na URL, para
/// não parar em log de acesso. Um login que venha junto é descartado, como no portal.</summary>
[ApiController]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfig.PolTv)]
[Route("api/tv")]
public sealed class TvController(IServicoTv tv) : ControllerBase, IActionFilter
{
    [HttpPost("chamadas")]
    public async Task<ActionResult<TelaTvDto>> Chamadas(TokenTv t, CancellationToken ct) =>
        await tv.ChamadasAsync(t.Token, ct) is { } tela ? tela : NotFound(new { erro = "Este painel não está ligado." });

    [NonAction]
    public void OnActionExecuting(ActionExecutingContext context) => context.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());

    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }
}

/// <summary>Os painéis de TV da clínica: só quem configura a clínica.</summary>
[ApiController]
[Route("api/paineis-tv")]
[Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
public sealed class PaineisTvController(IServicoPaineisTv paineis) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<PainelTvDto>> Listar(CancellationToken ct) => paineis.ListarAsync(ct);

    [HttpPost]
    public async Task<IActionResult> Criar(NovoPainelTv novo, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await paineis.CriarAsync(novo, ct));

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Revogar(long id, CancellationToken ct)
    {
        await paineis.RevogarAsync(id, ct);
        return NoContent();
    }
}
