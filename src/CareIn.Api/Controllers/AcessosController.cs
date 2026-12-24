using CareIn.Api.Seguranca;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Quem entrou, quando, de que IP e navegador. Mesma permissão da trilha: o dono, ou quem ele
/// autorizar.</summary>
[ApiController]
[Route("api/acessos")]
[Authorize(Policy = nameof(Permissao.VerTrilha))]
public sealed class AcessosController(IServicoAcessos acessos) : ControllerBase
{
    [HttpGet]
    public Task<HistoricoDeAcessos> Historico([FromQuery] long? usuarioId, [FromQuery] int pagina = 1, CancellationToken ct = default) =>
        acessos.HistoricoAsync(usuarioId, pagina, ClaimsDoToken.VersaoSessaoDe(User), ct);
}
