using CareIn.Api.Seguranca;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

public sealed record RespostaToken(string Token, DateTime ExpiraEm, UsuarioLogado Usuario);

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IServicoAutenticacao auth, GeradorToken gerador) : ControllerBase
{
    /// <summary>Mensagem ÚNICA para senha errada, conta inexistente, inativa ou bloqueada: qualquer
    /// diferença diria a quem tenta se o e-mail existe.</summary>
    public const string Recusa = "E-mail ou senha incorretos.";

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolLogin)]
    public async Task<ActionResult<RespostaToken>> Login(PedidoLogin pedido, CancellationToken ct)
    {
        var resposta = await auth.EntrarAsync(pedido, RateLimitingConfig.Ip(HttpContext), ct);
        if (resposta.Resultado != ResultadoLogin.Ok || resposta.Usuario is not { } u)
            return Unauthorized(new { erro = Recusa });

        var (token, expira) = gerador.Gerar(u);
        return new RespostaToken(token, expira,
            new UsuarioLogado(u.Id, u.Nome, u.Email, Papeis.Texto(u.Papel), u.Clinica, u.Permissoes));
    }

    [HttpGet("eu")]
    [SemAceiteLegal]
    public Task<UsuarioLogado> Eu(CancellationToken ct) => auth.EuAsync(ct);
}
