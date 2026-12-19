using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Grade semanal, exceções de um dia, bloqueios e feriados. Ler é `VerAgenda`; alterar é
/// `GerenciarGrade` (cada rota pede só o seu gesto, sem somar os dois). Horas em texto, na hora local da clínica.</summary>
[ApiController]
[Route("api")]
public sealed class GradeController(IServicoGrade grade) : ControllerBase
{
    // ==================================================================== grade semanal
    [HttpGet("profissionais/{id:long}/grade")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<GradeDto> Grade(long id, CancellationToken ct) => grade.GradeAsync(id, ct);

    [HttpPut("profissionais/{id:long}/grade")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public Task<GradeDto> AlterarGrade(long id, AlteracaoGrade alteracao, CancellationToken ct) =>
        grade.AlterarGradeAsync(id, alteracao, ct);

    // ==================================================================== exceções
    [HttpGet("profissionais/{id:long}/excecoes")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<IReadOnlyList<ExcecaoDto>> Excecoes(long id, [FromQuery] string? de, [FromQuery] string? ate, CancellationToken ct) =>
        grade.ExcecoesAsync(id, de, ate, ct);

    [HttpPut("profissionais/{id:long}/excecoes/{data}")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public Task<ExcecaoDto> DefinirExcecao(long id, string data, DefinicaoExcecao definicao, CancellationToken ct) =>
        grade.DefinirExcecaoAsync(id, data, definicao, ct);

    [HttpDelete("profissionais/{id:long}/excecoes/{data}")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public async Task<IActionResult> RemoverExcecao(long id, string data, CancellationToken ct)
    {
        await grade.RemoverExcecaoAsync(id, data, ct);
        return NoContent();
    }

    /// <summary>Valida e conta as consultas que ficariam fora, sem gravar (a tela avisa enquanto edita).</summary>
    [HttpPost("profissionais/{id:long}/grade/simular")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public Task<GradeDto> SimularGrade(long id, AlteracaoGrade alteracao, CancellationToken ct) =>
        grade.SimularGradeAsync(id, alteracao, ct);

    [HttpGet("grade/hoje")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<QuemAtendeHojeDto> QuemAtendeHoje(CancellationToken ct) => grade.QuemAtendeHojeAsync(ct);

    [HttpGet("profissionais/{id:long}/disponibilidade")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<DisponibilidadeDoDia> Disponibilidade(long id, [FromQuery] string data, CancellationToken ct) =>
        grade.DisponibilidadeAsync(id, data, ct);

    // ==================================================================== bloqueios
    [HttpGet("bloqueios")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<IReadOnlyList<BloqueioDto>> Bloqueios([FromQuery] long? profissionalId, CancellationToken ct) =>
        grade.BloqueiosAsync(profissionalId, ct);

    [HttpPost("bloqueios")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public async Task<ActionResult<BloqueioDto>> CriarBloqueio(NovoBloqueio novo, CancellationToken ct)
    {
        var b = await grade.CriarBloqueioAsync(novo, ct);
        return Created($"/api/bloqueios/{b.Id}", b);
    }

    [HttpDelete("bloqueios/{id:long}")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public async Task<IActionResult> RemoverBloqueio(long id, CancellationToken ct)
    {
        await grade.RemoverBloqueioAsync(id, ct);
        return NoContent();
    }

    // ==================================================================== feriados
    [HttpGet("feriados")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<IReadOnlyList<FeriadoDto>> Feriados([FromQuery] int? ano, CancellationToken ct) => grade.FeriadosAsync(ano, ct);

    [HttpPost("feriados")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public async Task<ActionResult<FeriadoDto>> CriarFeriado(NovoFeriado novo, CancellationToken ct)
    {
        var f = await grade.CriarFeriadoAsync(novo, ct);
        return Created($"/api/feriados/{f.Id}", f);
    }

    [HttpPost("feriados/importar")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public Task<IReadOnlyList<FeriadoDto>> ImportarFeriados(ImportacaoFeriados importacao, CancellationToken ct) =>
        grade.ImportarFeriadosAsync(importacao.Ano, ct);

    [HttpDelete("feriados/{id:long}")]
    [Authorize(Policy = nameof(Permissao.GerenciarGrade))]
    public async Task<IActionResult> RemoverFeriado(long id, CancellationToken ct)
    {
        await grade.RemoverFeriadoAsync(id, ct);
        return NoContent();
    }
}
