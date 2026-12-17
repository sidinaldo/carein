using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>O prontuário simples (Fase 4, bloco 3). A rota já barra quem não tem o gesto (a recepção);
/// o serviço exige, além disso, que a pessoa seja profissional ativo da clínica. Paciente de outra
/// clínica = 404. Toda leitura (abrir, baixar, exportar) vai à trilha. Nada aqui apaga, exceto o
/// rascunho que nunca foi assinado.</summary>
[ApiController]
[Route("api/pacientes/{pacienteId:long}/prontuario")]
public sealed class ProntuarioController(IServicoProntuario prontuario) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = nameof(Permissao.LerProntuario))]
    public async Task<ProntuarioDto> Abrir(long pacienteId, CancellationToken ct)
    {
        SemCache();
        return await prontuario.AbrirAsync(pacienteId, ct);
    }

    [HttpPost("registros")]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    public async Task<ActionResult<RegistroClinicoDto>> Criar(long pacienteId, NovoRegistroClinico novo, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await prontuario.CriarAsync(pacienteId, novo, ct));

    [HttpPut("registros/{registroId:long}")]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    public Task<RegistroClinicoDto> Editar(long pacienteId, long registroId, EdicaoRegistroClinico edicao, CancellationToken ct) =>
        prontuario.EditarAsync(pacienteId, registroId, edicao, ct);

    [HttpDelete("registros/{registroId:long}")]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    public async Task<IActionResult> Descartar(long pacienteId, long registroId, CancellationToken ct)
    {
        await prontuario.DescartarRascunhoAsync(pacienteId, registroId, ct);
        return NoContent();
    }

    [HttpPost("registros/{registroId:long}/assinar")]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    public Task<RegistroClinicoDto> Assinar(long pacienteId, long registroId, CancellationToken ct) =>
        prontuario.AssinarAsync(pacienteId, registroId, ct);

    [HttpPost("registros/{registroId:long}/adendos")]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    public async Task<ActionResult<RegistroClinicoDto>> Adendar(long pacienteId, long registroId, NovoAdendo adendo, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await prontuario.AdendarAsync(pacienteId, registroId, adendo, ct));

    /// <summary>Multipart: `arquivo`, `tipo` (exame, atestado, receita, outro) e `descricao`.</summary>
    [HttpPost("documentos")]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    [RequestSizeLimit(17 * 1024 * 1024)]
    public async Task<ActionResult<DocumentoClinicoDto>> Anexar(long pacienteId, [FromForm] IFormFile? arquivo,
        [FromForm] string? tipo, [FromForm] string? descricao, CancellationToken ct)
    {
        if (arquivo is null) throw new RegraDeNegocioException("Escolha o arquivo.");
        using var m = new MemoryStream();
        await arquivo.CopyToAsync(m, ct);
        return StatusCode(StatusCodes.Status201Created,
            await prontuario.AnexarAsync(pacienteId, tipo ?? "", descricao ?? "", m.ToArray(), arquivo.ContentType, ct));
    }

    [HttpGet("documentos/{documentoId:long}/arquivo")]
    [Authorize(Policy = nameof(Permissao.LerProntuario))]
    public async Task<IActionResult> Baixar(long pacienteId, long documentoId, CancellationToken ct)
    {
        var a = await prontuario.BaixarAsync(pacienteId, documentoId, ct);
        SemCache();
        return File(a.Conteudo, a.TipoConteudo, a.Nome);
    }

    [HttpGet("exportacao")]
    [Authorize(Policy = nameof(Permissao.LerProntuario))]
    public async Task<IActionResult> Exportar(long pacienteId, CancellationToken ct)
    {
        var a = await prontuario.ExportarAsync(pacienteId, ct);
        SemCache();
        return File(a.Conteudo, a.TipoConteudo, a.Nome);
    }

    private void SemCache()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
    }
}

/// <summary>Os modelos de anamnese da clínica: quem lê prontuário vê; quem escreve (profissional) edita.</summary>
[ApiController]
[Route("api/modelos-anamnese")]
public sealed class ModelosAnamneseController(IServicoProntuario prontuario) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = nameof(Permissao.LerProntuario))]
    public Task<IReadOnlyList<ModeloAnamneseDto>> Listar(CancellationToken ct) => prontuario.ModelosAsync(ct);

    [HttpPost]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    public async Task<ActionResult<ModeloAnamneseDto>> Criar(DadosModeloAnamnese dados, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await prontuario.CriarModeloAsync(dados, ct));

    [HttpPut("{id:long}")]
    [Authorize(Policy = nameof(Permissao.EscreverProntuario))]
    public Task<ModeloAnamneseDto> Alterar(long id, DadosModeloAnamnese dados, CancellationToken ct) =>
        prontuario.AlterarModeloAsync(id, dados, ct);
}
