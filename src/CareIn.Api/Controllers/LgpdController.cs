using CareIn.Api.Seguranca;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>Documentos legais. Os vigentes de termos e privacidade são PÚBLICOS (quem ainda não tem
/// conta precisa poder ler); pendências e aceite são da pessoa logada e valem sem o aceite em dia.</summary>
[ApiController]
[Route("api/legal")]
public sealed class LegalController(IServicoLegal legal) : ControllerBase
{
    [HttpGet("{tipo}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolPortal)]
    public Task<DocumentoLegalDto> Atual(string tipo, CancellationToken ct) => legal.AtualAsync(tipo, ct);

    [HttpGet("pendencias")]
    [SemAceiteLegal]
    public Task<PendenciasLegais> Pendencias(CancellationToken ct) => legal.PendenciasAsync(ct);

    [HttpPost("aceites")]
    [SemAceiteLegal]
    public async Task<IActionResult> Aceitar(AceiteDeDocumentos aceite, [FromServices] Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
        [FromServices] CareIn.Core.IContextoClinica contexto, CancellationToken ct)
    {
        await legal.AceitarAsync(aceite, RateLimitingConfig.Ip(HttpContext), ct);
        cache.Remove(FiltroAceiteLegal.Chave(contexto.UsuarioId));
        return NoContent();
    }

    /// <summary>Quem da clínica aceitou o quê: só o dono, que responde pela clínica.</summary>
    [HttpGet("aceites")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public Task<IReadOnlyList<AceiteLegalDto>> Aceites(CancellationToken ct) => legal.AceitesDaClinicaAsync(ct);
}

/// <summary>Direitos do titular. Ver o consentimento e registrar o pedido: quem vê pacientes (a recepção
/// recebe o pedido). Exportar, anonimizar e concluir o pedido: o dono, que responde pela controladora.</summary>
[ApiController]
public sealed class PrivacidadeController(IServicoPrivacidade privacidade) : ControllerBase
{
    [HttpGet("api/pacientes/{id:long}/privacidade")]
    [Authorize(Policy = nameof(Permissao.VerPacientes))]
    public Task<PrivacidadePaciente> Paciente(long id, CancellationToken ct) => privacidade.PacienteAsync(id, ct);

    /// <summary>A recepção registra que o paciente autorizou receber lembretes.</summary>
    [HttpPost("api/pacientes/{id:long}/autorizacao-lembrete")]
    [Authorize(Policy = nameof(Permissao.GerenciarPacientes))]
    public async Task<IActionResult> AutorizarLembretes(long id, NovaAutorizacaoLembrete autorizacao, CancellationToken ct)
    {
        await privacidade.AutorizarLembretesAsync(id, autorizacao, ct);
        return NoContent();
    }

    [HttpGet("api/pacientes/{id:long}/exportacao")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public async Task<IActionResult> Exportar(long id, CancellationToken ct)
    {
        var dados = await privacidade.ExportarAsync(id, ct);
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.ContentDisposition = $"attachment; filename=\"paciente-{id}.json\"";
        return new JsonResult(dados);
    }

    [HttpPost("api/pacientes/{id:long}/anonimizar")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public async Task<IActionResult> Anonimizar(long id, CancellationToken ct)
    {
        await privacidade.AnonimizarAsync(id, ct);
        return NoContent();
    }

    [HttpGet("api/lgpd/solicitacoes")]
    [Authorize(Policy = nameof(Permissao.VerPacientes))]
    public Task<IReadOnlyList<SolicitacaoTitularDto>> Solicitacoes([FromQuery] string? estado, CancellationToken ct) =>
        privacidade.SolicitacoesAsync(estado, ct);

    [HttpPost("api/lgpd/solicitacoes")]
    [Authorize(Policy = nameof(Permissao.VerPacientes))]
    public async Task<IActionResult> Registrar(NovaSolicitacaoTitular nova, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await privacidade.RegistrarAsync(nova, ct));

    [HttpGet("api/lgpd/solicitacoes/prazo")]
    [Authorize(Policy = nameof(Permissao.VerPacientes))]
    public Task<PrazoSolicitacaoDto> Prazo(CancellationToken ct) => privacidade.PrazoNovaSolicitacaoAsync(ct);

    [HttpPost("api/lgpd/solicitacoes/{id:long}/concluir")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public Task<SolicitacaoTitularDto> Concluir(long id, ConclusaoSolicitacao c, CancellationToken ct) => privacidade.ConcluirAsync(id, c, ct);

    [HttpGet("api/lgpd/encarregado")]
    [Authorize(Policy = nameof(Permissao.VerPacientes))]
    public Task<EncarregadoDto> Encarregado(CancellationToken ct) => privacidade.EncarregadoAsync(ct);

    [HttpPut("api/lgpd/encarregado")]
    [Authorize(Policy = nameof(Permissao.ConfigurarClinica))]
    public Task<EncarregadoDto> AlterarEncarregado(EncarregadoDto e, CancellationToken ct) => privacidade.AlterarEncarregadoAsync(e, ct);
}
