using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Profissionais, especialidades e tipos de consulta. Ler é de toda a equipe (a agenda e a
/// marcação precisam); criar e alterar é `GerenciarCadastros`. Não há DELETE: desativa-se.</summary>
[ApiController]
[Route("api")]
public sealed class CadastrosClinicosController(IServicoCadastrosClinicos cadastros) : ControllerBase
{
    // ==================================================================== especialidades
    [HttpGet("especialidades")]
    public Task<IReadOnlyList<EspecialidadeDto>> Especialidades([FromQuery] bool incluirInativas, CancellationToken ct) =>
        cadastros.EspecialidadesAsync(incluirInativas, ct);

    [HttpPost("especialidades")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public async Task<ActionResult<EspecialidadeDto>> CriarEspecialidade(NovaEspecialidade nova, CancellationToken ct)
    {
        var e = await cadastros.CriarEspecialidadeAsync(nova, ct);
        return Created($"/api/especialidades/{e.Id}", e);
    }

    [HttpPut("especialidades/{id:long}")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public Task<EspecialidadeDto> AlterarEspecialidade(long id, AlteracaoEspecialidade alteracao, CancellationToken ct) =>
        cadastros.AlterarEspecialidadeAsync(id, alteracao, ct);

    // ==================================================================== profissionais
    [HttpGet("profissionais")]
    public Task<IReadOnlyList<ProfissionalDto>> Profissionais([FromQuery] bool incluirInativos, CancellationToken ct) =>
        cadastros.ProfissionaisAsync(incluirInativos, ct);

    [HttpGet("profissionais/opcoes")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public Task<OpcoesProfissionalDto> OpcoesProfissional(CancellationToken ct) => cadastros.OpcoesProfissionalAsync(ct);

    [HttpPost("profissionais/{id:long}/desativar")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public Task<ProfissionalDesativadoDto> DesativarProfissional(long id, DesativacaoProfissional pedido, CancellationToken ct) =>
        cadastros.DesativarProfissionalAsync(id, pedido, ct);

    [HttpGet("profissionais/{id:long}")]
    public Task<ProfissionalDto> Profissional(long id, CancellationToken ct) => cadastros.ProfissionalAsync(id, ct);

    [HttpPost("profissionais")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public async Task<ActionResult<ProfissionalDto>> CriarProfissional(NovoProfissional novo, CancellationToken ct)
    {
        var p = await cadastros.CriarProfissionalAsync(novo, ct);
        return Created($"/api/profissionais/{p.Id}", p);
    }

    [HttpPut("profissionais/{id:long}")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public Task<ProfissionalDto> AlterarProfissional(long id, AlteracaoProfissional alteracao, CancellationToken ct) =>
        cadastros.AlterarProfissionalAsync(id, alteracao, ct);

    // ==================================================================== tipos de consulta
    [HttpGet("tipos-consulta")]
    public Task<IReadOnlyList<TipoConsultaDto>> TiposConsulta([FromQuery] bool incluirInativos, CancellationToken ct) =>
        cadastros.TiposConsultaAsync(incluirInativos, ct);

    [HttpPost("tipos-consulta")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public async Task<ActionResult<TipoConsultaDto>> CriarTipoConsulta(NovoTipoConsulta novo, CancellationToken ct)
    {
        var t = await cadastros.CriarTipoConsultaAsync(novo, ct);
        return Created($"/api/tipos-consulta/{t.Id}", t);
    }

    [HttpPut("tipos-consulta/{id:long}")]
    [Authorize(Policy = nameof(Permissao.GerenciarCadastros))]
    public Task<TipoConsultaDto> AlterarTipoConsulta(long id, AlteracaoTipoConsulta alteracao, CancellationToken ct) =>
        cadastros.AlterarTipoConsultaAsync(id, alteracao, ct);
}
