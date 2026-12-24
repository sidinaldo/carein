using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Importar a agenda já marcada, conferir e liberar os lembretes. É do dono (`ConfigurarClinica`).</summary>
[ApiController]
[Route("api/agenda-importada")]
[Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
public sealed class AgendaImportadaController(IServicoAgendaImportada agenda) : ControllerBase
{
    private const int LimiteDoPedido = 4 * 1024 * 1024;

    [HttpGet]
    public Task<TelaDeAgenda> Tela(CancellationToken ct) => agenda.TelaAsync(ct);

    /// <summary>Lê planilha ou texto colado e devolve conferido. Não grava.</summary>
    [HttpPost("ler")]
    [RequestSizeLimit(LimiteDoPedido)]
    public async Task<ConferenciaDeAgenda> Ler([FromForm] IFormFile? arquivo, [FromForm] string? texto, [FromForm] string? dddPadrao, CancellationToken ct)
    {
        byte[]? bytes = null;
        if (arquivo is not null)
        {
            using var memoria = new MemoryStream();
            await arquivo.CopyToAsync(memoria, ct);
            bytes = memoria.ToArray();
        }
        return await agenda.LerAsync(texto, bytes, arquivo?.FileName, dddPadrao, ct);
    }

    [HttpPost("conferir")]
    public Task<ConferenciaDeAgenda> Conferir(PedidoDeAgenda pedido, CancellationToken ct) => agenda.ConferirAsync(pedido, ct);

    [HttpPost("importar")]
    public Task<AgendaImportada> Importar(PedidoDeAgenda pedido, CancellationToken ct) => agenda.ImportarAsync(pedido, ct);

    /// <summary>As consultas futuras desta importação, por dia, para o dono conferir. Só lê.</summary>
    [HttpGet("importacoes/{id:long}")]
    public Task<AgendaParaConferir> ParaConferir(long id, CancellationToken ct) => agenda.ParaConferirAsync(id, ct);

    [HttpPost("importacoes/{id:long}/liberar")]
    public Task<LembretesLiberados> Liberar(long id, CancellationToken ct) => agenda.LiberarAsync(id, ct);

    /// <summary>Quantas consultas sairiam e quantas ficam. Só lê.</summary>
    [HttpGet("importacoes/{id:long}/desfazer")]
    public Task<EfeitoNaAgenda> Efeito(long id, CancellationToken ct) => agenda.EfeitoAsync(id, ct);

    [HttpPost("importacoes/{id:long}/desfazer")]
    public Task<EfeitoNaAgenda> Desfazer(long id, CancellationToken ct) => agenda.DesfazerAsync(id, ct);
}
