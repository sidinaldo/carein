using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>A clínica do token. Ver os dados é de todos da equipe (o fuso é de todos); alterar é
/// `ConfigurarClinica`, indelegável.</summary>
[ApiController]
[Route("api/clinica")]
public sealed class ClinicaController(IServicoClinica clinica) : ControllerBase
{
    [HttpGet]
    public Task<DadosClinica> Obter(CancellationToken ct) => clinica.ObterAsync(ct);

    [HttpPut]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public Task<DadosClinica> Alterar(AlteracaoClinica alteracao, CancellationToken ct) => clinica.AlterarAsync(alteracao, ct);

    [HttpGet("primeiros-passos")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public Task<OnboardingDto> PrimeirosPassos(CancellationToken ct) => clinica.OnboardingAsync(ct);
}
