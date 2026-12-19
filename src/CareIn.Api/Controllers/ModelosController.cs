using CareIn.Core.Seguranca;
using CareIn.Api.Seguranca;
using CareIn.Core.Whatsapp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Os templates da API oficial (só utilidade). Só o DONO: template é configuração. Sem o
/// oficial liberado pelo operador, toda rota responde 403.</summary>
[ApiController]
[Route("api/modelos")]
[Authorize(Policy = nameof(Permissao.GerenciarModelos))]
public class ModelosController(IServicoModelos servico) : ControllerBase
{
    [HttpGet]
    public Task<ModelosDaClinicaDto> Listar(CancellationToken ct) => servico.ListarAsync(ct);

    [HttpPost]
    public async Task<IActionResult> Criar([FromBody] NovoModelo novo, CancellationToken ct)
    {
        var id = await servico.CriarAsync(novo, ct);
        return StatusCode(StatusCodes.Status201Created, new { id });
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Editar(long id, [FromBody] NovoModelo novo, CancellationToken ct)
    {
        await servico.EditarAsync(id, novo, ct);
        return NoContent();
    }

    [HttpPost("{id:long}/submeter")]
    public Task<ModeloDto> Submeter(long id, CancellationToken ct) => servico.SubmeterAsync(id, ct);

    /// <summary>Manda o template aprovado, com dados de exemplo, a um número da própria clínica.</summary>
    [HttpPost("{id:long}/testar")]
    public Task<TesteDeModeloDto> Testar(long id, [FromBody] TesteDeModelo teste, CancellationToken ct) => servico.TestarAsync(id, teste, ct);

    [HttpPost("{id:long}/atualizar")]
    public Task<ModeloDto> Atualizar(long id, CancellationToken ct) => servico.AtualizarAsync(id, ct);

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Excluir(long id, CancellationToken ct)
    {
        await servico.ExcluirAsync(id, ct);
        return NoContent();
    }
}
