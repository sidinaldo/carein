using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Pacientes: buscar e ver a ficha é `ver_pacientes` (toda a equipe); cadastrar e editar é
/// `gerenciar_pacientes`. Não há DELETE: o paciente sai das buscas desativado.</summary>
[ApiController]
[Route("api/pacientes")]
public sealed class PacientesController(IServicoPacientes pacientes) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = nameof(Permissao.VerPacientes))]
    public Task<IReadOnlyList<PacienteResumo>> Buscar([FromQuery] string? busca, [FromQuery] bool inativos, [FromQuery] string? filtro, CancellationToken ct) =>
        pacientes.BuscarAsync(busca, inativos, ct, filtro);

    [HttpGet("{id:long}")]
    [Authorize(Policy = nameof(Permissao.VerPacientes))]
    public Task<PacienteDetalhe> Obter(long id, CancellationToken ct) => pacientes.ObterAsync(id, ct);

    [HttpPost]
    [Authorize(Policy = nameof(Permissao.GerenciarPacientes))]
    public async Task<ActionResult<PacienteDto>> Criar(DadosPaciente dados, CancellationToken ct)
    {
        var p = await pacientes.CriarAsync(dados, ct);
        return Created($"/api/pacientes/{p.Id}", p);
    }

    [HttpPut("{id:long}")]
    [Authorize(Policy = nameof(Permissao.GerenciarPacientes))]
    public Task<PacienteDto> Alterar(long id, DadosPaciente dados, CancellationToken ct) => pacientes.AlterarAsync(id, dados, ct);
}
