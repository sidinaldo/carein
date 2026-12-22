using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>A sala de espera de hoje (Fase 4, bloco 1): leitura de quem vê a agenda. Os gestos
/// (check-in, chamar, encerrar) moram em `api/consultas/{id}/...`.</summary>
[ApiController]
[Route("api/sala-de-espera")]
[Authorize(Policy = nameof(Permissao.VerAgenda))]
public sealed class SalaDeEsperaController(IServicoSalaDeEspera sala, IServicoPaineisTv paineis) : ControllerBase
{
    [HttpGet]
    public Task<SalaDeEsperaDto> Obter([FromQuery] long? profissionalId, CancellationToken ct) => sala.ObterAsync(profissionalId, ct);

    /// <summary>Os endereços dos painéis de TV, para ligar a TV sem criar outro. Quem vê a sala já vê
    /// mais do que a TV mostra; criar e revogar continuam só de quem configura a clínica.</summary>
    [HttpGet("tvs")]
    public Task<IReadOnlyList<LinkTvDto>> Tvs(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return paineis.LinksAsync(ct);
    }
}
