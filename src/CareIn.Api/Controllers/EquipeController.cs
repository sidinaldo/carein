using CareIn.Api.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>A equipe da clínica do token. Id de outra clínica = 404, igual a id inexistente.</summary>
[ApiController]
[Route("api/equipe")]
public sealed class EquipeController(IServicoEquipe equipe) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<MembroEquipe>> Listar(CancellationToken ct) => equipe.ListarAsync(ct);

    [HttpGet("{id:long}")]
    public Task<MembroEquipe> Obter(long id, CancellationToken ct) => equipe.ObterAsync(id, ct);

    [HttpPost]
    [Authorize(Policy = Politicas.SoDono)]
    public async Task<ActionResult<MembroEquipe>> Criar(NovoMembro novo, CancellationToken ct)
    {
        var criado = await equipe.CriarAsync(novo, ct);
        return CreatedAtAction(nameof(Obter), new { id = criado.Id }, criado);
    }

    [HttpPut("{id:long}/papel")]
    [Authorize(Policy = Politicas.SoDono)]
    public Task<MembroEquipe> MudarPapel(long id, NovoPapel novo, CancellationToken ct) =>
        equipe.MudarPapelAsync(id, novo, ct);
}
