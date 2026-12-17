using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>Os lembretes da clínica: ligar, número, templates e horário de envio. Mexe no que sai em
/// nome da clínica, então é de quem configura a clínica.</summary>
[ApiController]
[Route("api/lembretes")]
[Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
public sealed class LembretesController(IServicoLembretes lembretes) : ControllerBase
{
    [HttpGet("configuracao")]
    public Task<ConfiguracaoLembretesDto> Obter(CancellationToken ct) => lembretes.ObterAsync(ct);

    [HttpPut("configuracao")]
    public Task<ConfiguracaoLembretesDto> Alterar(AlteracaoLembretes alteracao, CancellationToken ct) =>
        lembretes.AlterarAsync(alteracao, ct);
}
