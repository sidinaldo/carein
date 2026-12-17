using CareIn.Core.Seguranca;
using CareIn.Api.Seguranca;
using CareIn.Core.Whatsapp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>===================== O DOWNLOAD DA MÍDIA =====================
/// Nunca URL pública (decisão do Muse): só com login, só da clínica do login (outra = 404), e
/// sempre como ANEXO, com `nosniff` e sem cache — o navegador não executa nem guarda o arquivo do
/// paciente. A tela baixa com o token e mostra a partir de um blob local.
/// ==========================================================</summary>
[ApiController]
[Route("api/midias")]
[Authorize(Policy = nameof(Permissao.AtenderConversas))]
public class MidiasController(IServicoMidias servico) : ControllerBase
{
    [HttpGet("{mensagemId:long}")]
    public async Task<IActionResult> Baixar(long mensagemId, CancellationToken ct)
    {
        var arquivo = await servico.AbrirAsync(mensagemId, ct);
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return File(arquivo.Conteudo, arquivo.Mime, arquivo.NomeArquivo);
    }
}
