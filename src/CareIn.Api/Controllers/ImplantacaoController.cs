using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>A implantação da clínica do token. O modelo muda o tipo da clínica, então é do dono
/// (`ConfigurarClinica`).</summary>
[ApiController]
[Route("api/implantacao")]
[Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
public sealed class ImplantacaoController(IServicoImplantacao implantacao) : ControllerBase
{
    /// <summary>O modelo contra o que a clínica já tem. Sem `tipo`, o que está salvo. Só lê.</summary>
    [HttpGet("modelo")]
    public Task<ConferenciaDoModelo> Conferir([FromQuery] string? tipo, [FromQuery] string[]? areas, CancellationToken ct) =>
        implantacao.ConferirModeloAsync(tipo, areas, ct);

    [HttpPut("modelo")]
    public Task<ModeloAplicado> Aplicar(AplicacaoDoModelo pedido, CancellationToken ct) => implantacao.AplicarModeloAsync(pedido, ct);
}
