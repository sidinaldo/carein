using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>O painel da recepção (Fase 3, bloco 5): a fila do dia e as métricas. Leitura de quem vê a
/// agenda.</summary>
[ApiController]
[Route("api/painel")]
[Authorize(Policy = nameof(Permissao.VerAgenda))]
public sealed class PainelController(IServicoPainel painel) : ControllerBase
{
    [HttpGet("fila-do-dia")]
    public Task<FilaDoDiaDto> FilaDoDia([FromQuery] string? data, [FromQuery] string? escopo, CancellationToken ct) =>
        painel.FilaDoDiaAsync(data, escopo, ct);

    [HttpGet("metricas")]
    public Task<MetricasDto> Metricas([FromQuery] string? de, [FromQuery] string? ate, CancellationToken ct) =>
        painel.MetricasAsync(de, ate, ct);
}
