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
public sealed class ImplantacaoController(IServicoImplantacao implantacao, IServicoGuiaImplantacao guia, IServicoQuemAtende quemAtende,
    IServicoGrade grade) : ControllerBase
{
    /// <summary>O modelo contra o que a clínica já tem. Sem `tipo`, o que está salvo. Só lê.</summary>
    [HttpGet("modelo")]
    public Task<ConferenciaDoModelo> Conferir([FromQuery] string? tipo, [FromQuery] string[]? areas, CancellationToken ct) =>
        implantacao.ConferirModeloAsync(tipo, areas, ct);

    [HttpPut("modelo")]
    public Task<ModeloAplicado> Aplicar(AplicacaoDoModelo pedido, CancellationToken ct) => implantacao.AplicarModeloAsync(pedido, ct);

    /// <summary>Os passos na ordem e o que cada um mostra. Só lê.</summary>
    [HttpGet("guia")]
    public Task<GuiaDaImplantacao> Guia(CancellationToken ct) => guia.GuiaAsync(ct);

    // ==================================================================== quem atende, em lote
    /// <summary>Lê o arquivo (.xlsx ou CSV) ou o texto colado e devolve conferido. Não grava.</summary>
    [HttpPost("quem-atende/ler")]
    [RequestSizeLimit(LimiteDoPedido)]
    [RequestFormLimits(MultipartBodyLengthLimit = LimiteDoPedido, ValueLengthLimit = LimiteDoPedido)]
    public async Task<ConferenciaQuemAtende> Ler([FromForm] IFormFile? arquivo, [FromForm] string? texto, CancellationToken ct)
    {
        byte[]? bytes = null;
        if (arquivo is not null)
        {
            using var memoria = new MemoryStream();
            await arquivo.CopyToAsync(memoria, ct);
            bytes = memoria.ToArray();
        }
        return await quemAtende.LerAsync(texto, bytes, arquivo?.FileName, ct);
    }
    private const int LimiteDoPedido = 3 * 1024 * 1024;

    [HttpPost("quem-atende/conferir")]
    public Task<ConferenciaQuemAtende> Conferir(ListaQuemAtende lista, CancellationToken ct) => quemAtende.ConferirAsync(lista, ct);

    [HttpPost("quem-atende")]
    public Task<QuemAtendeGravado> Gravar(ListaQuemAtende lista, CancellationToken ct) => quemAtende.GravarAsync(lista, ct);

    // ==================================================================== semana sugerida
    [HttpGet("semana")]
    public Task<SemanaSugerida> Semana(CancellationToken ct) => grade.SemanaSugeridaAsync(ct);

    [HttpPut("semana")]
    public Task<SemanaAplicada> AplicarSemana(AplicacaoDaSemana semana, CancellationToken ct) => grade.AplicarSemanaAsync(semana, ct);

    // ==================================================================== consulta de teste
    [HttpPost("teste")]
    public Task<ConsultaDeTesteDto> MarcarTeste(NovaConsultaDeTeste nova, CancellationToken ct) => guia.MarcarTesteAsync(nova, ct);

    [HttpDelete("teste")]
    public async Task<IActionResult> ApagarTeste(CancellationToken ct)
    {
        await guia.ApagarTesteAsync(ct);
        return NoContent();
    }
}
