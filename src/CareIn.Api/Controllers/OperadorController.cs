using CareIn.Api.Seguranca;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Controllers;

/// <summary>===================== A TELA DO OPERADOR SOFTIO (FASE 4, BLOCO 6) =====================
/// Mesma credencial da área admin: a chave no cabeçalho `X-Chave-Admin`, digitada pelo operador ao
/// abrir a tela /operador e guardada só na memória da aba (decisão do Muse). Leituras num balde de
/// 120/h por IP; ações (bloquear, desbloquear, convite) no balde de 60/h do `PolAdmin`.
///
/// ⚠️ Nada de paciente sai daqui: a clínica como cliente, a equipe, o WhatsApp e números agregados.
/// ⚠️ A chave nunca vai para log, trilha ou resposta (ver `AdminController`).
/// ==========================================================================================</summary>
[ApiController]
[Route("api/admin/operador/clinicas")]
[AllowAnonymous]
public sealed class OperadorController(
    IServicoOperador operador, IServicoNovaSenha novaSenha, OpcoesCadastro opcoes, ILogger<OperadorController> log) : ControllerBase
{
    [HttpGet]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<IReadOnlyList<ClinicaDoOperador>>> Listar(
        [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return Ok(await operador.ListarAsync(ct));
    }

    [HttpGet("{id:long}")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public async Task<ActionResult<DetalheClinicaOperador>> Detalhar(
        long id, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await operador.DetalharAsync(id, ct);
    }

    [HttpPost("{id:long}/bloqueio")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<ClinicaDoOperador>> Bloquear(
        long id, BloqueioDeClinica bloqueio, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await operador.BloquearAsync(id, bloqueio.Motivo, RateLimitingConfig.Ip(HttpContext), ct);
    }

    [HttpDelete("{id:long}/bloqueio")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<ClinicaDoOperador>> Desbloquear(
        long id, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await operador.DesbloquearAsync(id, RateLimitingConfig.Ip(HttpContext), ct);
    }

    /// <summary>Marca ou desmarca a clínica como demonstração (selo; fora das contas de ativação).</summary>
    [HttpPut("{id:long}/demonstracao")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<ClinicaDoOperador>> MarcarDemonstracao(
        long id, MarcaDeDemonstracao corpo, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        return await operador.MarcarDemonstracaoAsync(id, corpo.Demonstracao, RateLimitingConfig.Ip(HttpContext), ct);
    }

    /// <summary>Gera um link de convite novo (o anterior deixa de valer) para quem ainda não aceitou.
    /// O token sai uma vez só, nesta resposta, para o operador entregar.</summary>
    [HttpPost("{id:long}/usuarios/{usuarioId:long}/convite")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<ConviteDoOperador>> ReenviarConvite(
        long id, long usuarioId, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        Response.Headers.CacheControl = "no-store";
        return await operador.ReenviarConviteAsync(id, usuarioId, RateLimitingConfig.Ip(HttpContext), ct);
    }

    /// <summary>Link de nova senha para um DONO que esqueceu a dele: uso único e prazo curto. O token sai uma
    /// vez só; o operador não vê nem define a senha.</summary>
    [HttpPost("{id:long}/usuarios/{usuarioId:long}/nova-senha")]
    [EnableRateLimiting(RateLimitingConfig.PolAdmin)]
    public async Task<ActionResult<ConviteDoOperador>> GerarNovaSenha(
        long id, long usuarioId, [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave, CancellationToken ct)
    {
        if (Barrar(chave) is { } barrado) return barrado;
        Response.Headers.CacheControl = "no-store";
        return await novaSenha.GerarParaDonoAsync(id, usuarioId, RateLimitingConfig.Ip(HttpContext),
            NomeDoNavegador.De(Request.Headers.UserAgent), ct);
    }

    /// <summary>Os tipos de clínica para a escolha em Nova clínica.</summary>
    [HttpGet("~/api/admin/operador/modelos")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public ActionResult<IReadOnlyList<OpcaoDeTipoDeClinica>> TiposDeClinica([FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave) =>
        Barrar(chave) ?? Ok(ServicoImplantacao.Opcoes);

    /// <summary>O que a clínica ganha ao nascer com este tipo. Só mostra: nada é gravado.</summary>
    [HttpGet("~/api/admin/operador/modelos/previa")]
    [EnableRateLimiting(RateLimitingConfig.PolAdminLeitura)]
    public ActionResult<PreviaDoModelo> PreviaDoModelo([FromQuery] string? tipo, [FromQuery] string[]? areas,
        [FromHeader(Name = ChaveAdmin.Cabecalho)] string? chave) =>
        Barrar(chave) ?? Ok(ServicoImplantacao.Previa(tipo, areas));

    /// <summary>Sem chave configurada, a rota "não existe"; chave errada = 401 sem eco.</summary>
    private ActionResult? Barrar(string? chave)
    {
        if (string.IsNullOrEmpty(opcoes.ChaveAdministracao)) return NotFound();
        if (ChaveAdmin.Confere(chave, opcoes.ChaveAdministracao)) return null;
        log.LogWarning("Chave de operador recusada: ip={Ip} rota={Rota}",
            RateLimitingConfig.Ip(HttpContext), HttpContext.Request.Path.Value);
        return Unauthorized(new { erro = "Chave inválida." });
    }
}
