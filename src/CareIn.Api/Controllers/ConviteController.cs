using CareIn.Api.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>O link do convite: ANÔNIMO (a pessoa ainda não tem senha), com o rate limit do login.
/// O token vai no CORPO, não na URL da API, para não parar em log de acesso.</summary>
[ApiController]
[Route("api/convite")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfig.PolLogin)]
public sealed class ConviteController(IServicoConvite convites) : ControllerBase
{
    public sealed record TokenConvite(string Token);
    public sealed record AceiteComToken(string Token, string Senha);

    [HttpPost("consultar")]
    public Task<ConviteParaAceitar> Consultar(TokenConvite pedido, CancellationToken ct) =>
        convites.ObterAsync(pedido.Token, ct);

    [HttpPost("aceitar")]
    public async Task<IActionResult> Aceitar(AceiteComToken pedido, CancellationToken ct)
    {
        await convites.AceitarAsync(pedido.Token, new AceiteConvite(pedido.Senha), RateLimitingConfig.Ip(HttpContext), ct);
        return NoContent();
    }
}
