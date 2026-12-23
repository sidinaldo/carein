using CareIn.Api.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>A área da equipe do CareIn: criar clínica. A credencial é a chave no cabeçalho
/// `X-Chave-Admin`, não um JWT — por isso a rota é anônima e TEM rate limit próprio.
///
/// ⚠️ A CHAVE É SEGREDO DE OPERADOR: vem só de user-secrets/variável de ambiente (nunca de código,
/// appsettings ou frontend), é comparada em tempo constante e NUNCA vai para log, trilha ou resposta.
/// A tentativa recusada é registrada só com IP e rota.</summary>
[ApiController]
[Route("api/admin")]
public sealed class AdminController(
    IServicoCadastro cadastro, OpcoesCadastro opcoes, ILogger<AdminController> log) : ControllerBase
{
    [HttpPost("clinicas")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolCadastro)]
    public async Task<ActionResult<ClinicaCriada>> CriarClinica(
        NovaClinica nova, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        // Desligado (sem chave configurada): a rota "não existe".
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Recusada();

        var criada = await cadastro.CriarClinicaAsync(nova, RateLimitingConfig.Ip(HttpContext), ct);
        Response.Headers.CacheControl = "no-store"; // pode levar o link do convite do dono, uma vez só
        return StatusCode(StatusCodes.Status201Created, criada);
    }

    /// <summary>Liga ou desliga o WhatsApp oficial de uma clínica. SÓ O OPERADOR: a clínica enxerga o
    /// estado (em `api/auth/eu`), mas não tem rota para mudá-lo — é recurso pago, com custo na Meta.</summary>
    [HttpPut("clinicas/{id:long}/whatsapp-oficial")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<WhatsappOficialDaClinica>> AlterarWhatsappOficial(
        long id, AlteracaoWhatsappOficial alteracao, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Recusada();

        return await cadastro.AlterarWhatsappOficialAsync(id, alteracao.Liberado, RateLimitingConfig.Ip(HttpContext), ct);
    }

    /// <summary>Muda o teto de números de WhatsApp de uma clínica (padrão 5). SÓ O OPERADOR.</summary>
    [HttpPut("clinicas/{id:long}/limite-conexoes")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<LimiteConexoesDaClinica>> AlterarLimiteConexoes(
        long id, AlteracaoLimiteConexoes alteracao, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Recusada();

        return await cadastro.AlterarLimiteConexoesAsync(id, alteracao, RateLimitingConfig.Ip(HttpContext), ct);
    }

    /// <summary>Os avisos que o operador precisa ver em todas as clínicas: críticos da Meta ainda não lidos
    /// e conexões que receberam mensagem só com LID (decisões do Muse no bloco 3).</summary>
    [HttpGet("whatsapp/alertas")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<AlertasWhatsappDto>> AlertasWhatsapp(
        [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave,
        [FromServices] CareIn.Infra.Servicos.AlertasWhatsappDoOperador alertas, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Recusada();
        return await alertas.LerAsync(ct);
    }

    /// <summary>Publica a versão nova de um documento legal (Fase 4, LGPD). SÓ O OPERADOR: o texto é da
    /// SoftIO. Quem ainda não aceitou a versão nova passa a ver o aceite ao entrar.</summary>
    [HttpPost("documentos-legais")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<DocumentoLegalDto>> PublicarDocumentoLegal(
        NovoDocumentoLegal novo, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, [FromServices] IServicoLegal legal,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Recusada();
        return StatusCode(StatusCodes.Status201Created, await legal.PublicarAsync(novo, ct));
    }

    /// <summary>As versões publicadas dos documentos legais, com quantas pessoas ainda não aceitaram a vigente.</summary>
    [HttpGet("documentos-legais")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<IReadOnlyList<DocumentoPublicado>>> DocumentosLegais(
        [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, [FromServices] IServicoLegal legal, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Recusada();
        return Ok(await legal.PublicadosAsync(ct));
    }

    /// <summary>Uma versão publicada, com o texto (para ler ou partir dela na próxima).</summary>
    [HttpGet("documentos-legais/{id:long}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<DocumentoLegalDto>> DocumentoLegal(
        long id, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, [FromServices] IServicoLegal legal, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (!ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return Recusada();
        return await legal.PublicadoAsync(id, ct);
    }

    /// <summary>Recusa sem eco: nem a chave recebida nem a esperada aparecem no log ou na resposta.</summary>
    private UnauthorizedObjectResult Recusada()
    {
        log.LogWarning("Chave de operador recusada: ip={Ip} rota={Rota}",
            RateLimitingConfig.Ip(HttpContext), HttpContext.Request.Path.Value);
        return Unauthorized(new { erro = "Chave inválida." });
    }
}
