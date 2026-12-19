using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Consultas: ler é de toda a equipe (`ver_agenda`); marcar, remarcar e mudar estado é de quem
/// agenda. Forçar encaixe e criar paciente na marcação pedem o gesto próprio, conferido no serviço.
/// Indicar retorno: quem agenda ou o próprio profissional da consulta (conferido no serviço).</summary>
[ApiController]
[Route("api/consultas")]
public sealed class ConsultasController(IServicoConsultas consultas) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<IReadOnlyList<ConsultaDto>> Listar([FromQuery] string de, [FromQuery] string? ate,
        [FromQuery] long? profissionalId, CancellationToken ct) =>
        consultas.ListarAsync(de, ate, profissionalId, ct);

    [HttpGet("{id:long}")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<ConsultaDetalhe> Obter(long id, CancellationToken ct) => consultas.ObterAsync(id, ct);

    [HttpPost]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public async Task<IActionResult> Marcar(NovaConsulta nova, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await consultas.MarcarAsync(nova, ct));

    [HttpPost("{id:long}/remarcar")]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public async Task<IActionResult> Remarcar(long id, Remarcacao r, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await consultas.RemarcarAsync(id, r, ct));

    [HttpPost("{id:long}/estado")]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public Task<ConsultaDto> Estado(long id, MudancaDeEstado m, CancellationToken ct) => consultas.MudarEstadoAsync(id, m, ct);

    [HttpPut("{id:long}/retorno")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<ConsultaDto> Retorno(long id, IndicacaoDeRetorno i, CancellationToken ct) => consultas.IndicarRetornoAsync(id, i, ct);

    // Sala de espera (Fase 4): check-in é de quem agenda; chamar e encerrar, de quem agenda ou do
    // próprio profissional (conferido no serviço).
    [HttpPost("{id:long}/check-in")]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public Task<ConsultaDto> CheckIn(long id, CancellationToken ct) => consultas.CheckInAsync(id, ct);

    [HttpDelete("{id:long}/check-in")]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public Task<ConsultaDto> DesfazerCheckIn(long id, CancellationToken ct) => consultas.DesfazerCheckInAsync(id, ct);

    [HttpPost("{id:long}/chamar")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<ConsultaDto> Chamar(long id, CancellationToken ct) => consultas.ChamarAsync(id, ct);

    [HttpPost("{id:long}/encerrar-e-chamar")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<ConsultaDto> EncerrarEChamar(long id, CancellationToken ct) => consultas.EncerrarEChamarAsync(id, ct);

    [HttpPost("{id:long}/finalizar")]
    [Authorize(Policy = nameof(Permissao.VerAgenda))]
    public Task<ConsultaDto> Finalizar(long id, CancellationToken ct) => consultas.FinalizarAsync(id, ct);
}
