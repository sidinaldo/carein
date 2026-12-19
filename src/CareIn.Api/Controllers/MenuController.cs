using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Os contadores do menu (qualquer pessoa logada; cada número só vem com o gesto dele).</summary>
[ApiController]
[Route("api/menu")]
public sealed class MenuController(IServicoContadoresDoMenu contadores) : ControllerBase
{
    [HttpGet("contadores")]
    public Task<ContadoresDoMenuDto> Contadores(CancellationToken ct) => contadores.ObterAsync(ct);
}
