using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>A lista de espera (Fase 3, bloco 4). Ver, incluir, tirar e oferecer vaga é de quem agenda;
/// ligar, prazo, número e template são da configuração da clínica.</summary>
[ApiController]
[Route("api/lista-espera")]
public sealed class ListaEsperaController(IServicoListaEspera lista) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public Task<ListaEsperaDto> Listar(CancellationToken ct) => lista.ListarAsync(ct);

    [HttpPost]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public async Task<IActionResult> Incluir(NovaEntradaLista nova, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await lista.IncluirAsync(nova, ct));

    [HttpDelete("{id:long}")]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public async Task<IActionResult> Retirar(long id, CancellationToken ct)
    {
        await lista.RetirarAsync(id, ct);
        return NoContent();
    }

    [HttpPost("vagas/{vagaId:long}/ofertar")]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public Task<VagaDto> Ofertar(long vagaId, OfertaManual oferta, CancellationToken ct) => lista.OfertarAsync(vagaId, oferta, ct);

    /// <summary>A vaga que o cancelamento da consulta abriu, com quem da fila combina (painel da agenda).</summary>
    [HttpGet("vagas/da-consulta/{consultaId:long}")]
    [Authorize(Policy = nameof(Permissao.Agendar))]
    public Task<VagaDaConsultaDto> VagaDaConsulta(long consultaId, CancellationToken ct) => lista.VagaDaConsultaAsync(consultaId, ct);

    [HttpGet("configuracao")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public Task<ConfiguracaoListaEsperaDto> Configuracao(CancellationToken ct) => lista.ObterConfiguracaoAsync(ct);

    [HttpPut("configuracao")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public Task<ConfiguracaoListaEsperaDto> Configurar(AlteracaoListaEspera alteracao, CancellationToken ct) =>
        lista.AlterarConfiguracaoAsync(alteracao, ct);
}
