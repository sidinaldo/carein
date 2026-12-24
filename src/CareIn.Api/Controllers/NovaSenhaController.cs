using CareIn.Api.Seguranca;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>O link de nova senha: ANÔNIMO (a pessoa esqueceu a senha), no mesmo limite por IP do convite.
/// O token vai no CORPO, nunca na URL da API.</summary>
[ApiController]
[Route("api/nova-senha")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfig.PolConvite)]
public sealed class NovaSenhaController(IServicoNovaSenha servico) : ControllerBase
{
    public sealed record TokenNovaSenha(string Token);
    public sealed record NovaSenhaComToken(string Token, string Senha);

    [HttpPost("consultar")]
    public Task<NovaSenhaParaCriar> Consultar(TokenNovaSenha pedido, CancellationToken ct) => servico.ObterAsync(pedido.Token, ct);

    [HttpPost("criar")]
    public async Task<IActionResult> Criar(NovaSenhaComToken pedido, CancellationToken ct)
    {
        await servico.UsarAsync(pedido.Token, pedido.Senha, RateLimitingConfig.Ip(HttpContext), NomeDoNavegador.De(Request.Headers.UserAgent), ct);
        return NoContent();
    }
}
