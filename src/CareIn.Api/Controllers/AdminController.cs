using CareIn.Api.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>A área da equipe do CareIn: criar clínica. A credencial é a chave no cabeçalho
/// `X-Chave-Admin`, não um JWT — por isso a rota é anônima e TEM rate limit próprio.</summary>
[ApiController]
[Route("api/admin")]
public sealed class AdminController(IServicoCadastro cadastro, OpcoesCadastro opcoes) : ControllerBase
{
    [HttpPost("clinicas")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolCadastro)]
    public async Task<ActionResult<ClinicaCriada>> CriarClinica(
        NovaClinica nova, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        // Desligado (sem chave configurada): a rota "não existe".
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Unauthorized(new { erro = "Chave inválida." });

        var criada = await cadastro.CriarClinicaAsync(nova, RateLimitingConfig.Ip(HttpContext), ct);
        return StatusCode(StatusCodes.Status201Created, criada);
    }

    /// <summary>Liga ou desliga o WhatsApp oficial de uma clínica. SÓ O OPERADOR: a clínica enxerga o
    /// estado (em `api/auth/eu`), mas não tem rota para mudá-lo — é recurso pago, com custo na Meta.</summary>
    [HttpPut("clinicas/{id:long}/whatsapp-oficial")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolCadastro)]
    public async Task<ActionResult<WhatsappOficialDaClinica>> AlterarWhatsappOficial(
        long id, AlteracaoWhatsappOficial alteracao, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Unauthorized(new { erro = "Chave inválida." });

        return await cadastro.AlterarWhatsappOficialAsync(id, alteracao.Liberado, RateLimitingConfig.Ip(HttpContext), ct);
    }
}
