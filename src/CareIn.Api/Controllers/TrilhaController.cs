using CareIn.Api.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

[ApiController]
[Route("api/trilha")]
[Authorize(Policy = Politicas.SoDono)]
public sealed class TrilhaController(IServicoTrilha trilha) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<EventoTrilha>> Recentes([FromQuery] int quantidade = 100, CancellationToken ct = default) =>
        trilha.RecentesAsync(quantidade, ct);
}
