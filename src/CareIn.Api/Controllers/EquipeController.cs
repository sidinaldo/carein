using CareIn.Api.Seguranca;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CareIn.Api.Controllers;

/// <summary>A equipe da clínica do token. Id de outra clínica = 404, igual a id inexistente. Mexer na
/// equipe é `GerenciarEquipe` — indelegável, só o dono. A lista também serve a quem tem
/// `GerenciarCadastros`, sem e-mail nem acesso das pessoas.</summary>
[ApiController]
[Route("api/equipe")]
public sealed class EquipeController(IServicoEquipe equipe, IServicoNovaSenha novaSenha) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = Politicas.ListarEquipe)]
    public Task<IReadOnlyList<MembroEquipe>> Listar(CancellationToken ct) => equipe.ListarAsync(ct);

    /// <summary>O que cada papel pode por padrão, da MESMA tabela que decide as rotas: a tela explica
    /// o papel sem repetir a regra.</summary>
    [HttpGet("papeis")]
    public IReadOnlyList<PapelExplicado> Papeis() =>
        new[] { PapelUsuario.Recepcionista, PapelUsuario.Medico, PapelUsuario.Dono }
            .Select(p => new PapelExplicado(CareIn.Core.Entidades.Papeis.Texto(p), CareIn.Core.Seguranca.Permissoes.NaApiPara(p))).ToList();

    [HttpGet("{id:long}")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public Task<MembroEquipe> Obter(long id, CancellationToken ct) => equipe.ObterAsync(id, ct);

    [HttpPost]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public async Task<ActionResult<MembroEquipe>> Criar(NovoMembro novo, CancellationToken ct)
    {
        var criado = await equipe.CriarAsync(novo, ct);
        return CreatedAtAction(nameof(Obter), new { id = criado.Id }, criado);
    }

    /// <summary>Convida sem senha: a resposta traz o token UMA vez, para o dono entregar o link.</summary>
    [HttpPost("convites")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public async Task<ActionResult<ConviteGerado>> Convidar(NovoConvite novo, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await equipe.ConvidarAsync(novo, ct));

    [HttpPost("{id:long}/convite")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public Task<ConviteGerado> RenovarConvite(long id, CancellationToken ct) => equipe.RenovarConviteAsync(id, ct);

    /// <summary>Link de uso único e prazo curto para quem esqueceu a senha. O token sai UMA vez; a senha
    /// atual não aparece em lugar nenhum e vale até o link ser usado.</summary>
    [HttpPost("{id:long}/nova-senha")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public async Task<ActionResult<LinkNovaSenhaGerado>> GerarNovaSenha(long id, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await novaSenha.GerarAsync(
            id, RateLimitingConfig.Ip(HttpContext), NomeDoNavegador.De(Request.Headers.UserAgent), ct));

    [HttpPut("{id:long}/papel")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public Task<MembroEquipe> MudarPapel(long id, NovoPapel novo, CancellationToken ct) =>
        equipe.MudarPapelAsync(id, novo, ct);

    [HttpPut("{id:long}/ativo")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public Task<MembroEquipe> AlterarAtivo(long id, AlteracaoAtivo alteracao, CancellationToken ct) =>
        equipe.AlterarAtivoAsync(id, alteracao, ct);

    [HttpGet("{id:long}/permissoes")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public Task<PermissoesDoMembro> Permissoes(long id, CancellationToken ct) => equipe.PermissoesAsync(id, ct);

    [HttpPut("{id:long}/permissoes")]
    [Authorize(Policy = nameof(Permissao.GerenciarEquipe))]
    public Task<PermissoesDoMembro> AlterarPermissao(long id, AlteracaoPermissao alteracao, CancellationToken ct) =>
        equipe.AlterarPermissaoAsync(id, alteracao, ct);
}
