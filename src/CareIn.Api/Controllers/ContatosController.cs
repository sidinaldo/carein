using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Importar a base de pacientes. É do dono (`ConfigurarClinica`): quem importa declara a origem e
/// quem pode receber lembrete, em nome da clínica.</summary>
[ApiController]
[Route("api/contatos")]
[Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
public sealed class ContatosController(IServicoContatos contatos) : ControllerBase
{
    /// <summary>Folga sobre o maior arquivo aceito (a agenda, com as fotos).</summary>
    private const int LimiteDoPedido = 16 * 1024 * 1024;

    [HttpGet]
    public Task<TelaDeContatos> Tela(CancellationToken ct) => contatos.TelaAsync(ct);

    /// <summary>Lê planilha, agenda (.vcf) ou texto colado e devolve conferido. Não grava.</summary>
    [HttpPost("ler")]
    [RequestSizeLimit(LimiteDoPedido)]
    [RequestFormLimits(MultipartBodyLengthLimit = LimiteDoPedido, ValueLengthLimit = LimiteDoPedido)]
    public async Task<ConferenciaDeContatos> Ler([FromForm] IFormFile? arquivo, [FromForm] string? texto, [FromForm] string? dddPadrao, CancellationToken ct)
    {
        byte[]? bytes = null;
        if (arquivo is not null)
        {
            using var memoria = new MemoryStream();
            await arquivo.CopyToAsync(memoria, ct);
            bytes = memoria.ToArray();
        }
        return await contatos.LerAsync(texto, bytes, arquivo?.FileName, dddPadrao, ct);
    }

    [HttpPost("conferir")]
    public Task<ConferenciaDeContatos> Conferir(PedidoDeContatos pedido, CancellationToken ct) => contatos.ConferirAsync(pedido, ct);

    [HttpPost("importar")]
    public Task<ContatosImportados> Importar(PedidoDeContatos pedido, CancellationToken ct) => contatos.ImportarAsync(pedido, ct);

    /// <summary>Quantos cadastros sairiam e quantos ficam. Só lê.</summary>
    [HttpGet("importacoes/{id:long}/desfazer")]
    public Task<EfeitoDeDesfazer> Efeito(long id, CancellationToken ct) => contatos.EfeitoAsync(id, ct);

    [HttpPost("importacoes/{id:long}/desfazer")]
    public Task<EfeitoDeDesfazer> Desfazer(long id, CancellationToken ct) => contatos.DesfazerAsync(id, ct);
}
