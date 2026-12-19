using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>O motor de slots: horários livres e conferência de um horário pedido. Só leitura.</summary>
[ApiController]
[Route("api/profissionais/{id:long}")]
[Authorize(Policy = nameof(Permissao.VerAgenda))]
public sealed class HorariosController(IServicoHorarios horarios) : ControllerBase
{
    [HttpGet("horarios")]
    public Task<OfertaDeHorarios> Horarios(long id, [FromQuery] string de, [FromQuery] string? ate,
        [FromQuery] long? tipoConsultaId, [FromQuery] long? especialidadeId, CancellationToken ct) =>
        horarios.HorariosAsync(id, tipoConsultaId, de, ate, ct, especialidadeId);

    [HttpGet("conferir")]
    public Task<ConferenciaDeHorario> Conferir(long id, [FromQuery] string inicio, [FromQuery] long? tipoConsultaId,
        [FromQuery] long? especialidadeId, CancellationToken ct) =>
        horarios.ConferirAsync(id, tipoConsultaId, inicio, ct, especialidadeId);
}
