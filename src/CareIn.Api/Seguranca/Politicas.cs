using CareIn.Core;
using CareIn.Core.Seguranca;
using Microsoft.AspNetCore.Authorization;

namespace CareIn.Api.Seguranca;

/// <summary>===================== AS POLÍTICAS DE ROTA =====================
///
/// Toda rota exige login por padrão (FallbackPolicy): rota nova esquecida sem atributo nasce
/// FECHADA. Além disso, uma política por GESTO (`[Authorize(Policy = nameof(Permissao.Agendar))]`),
/// decidida por `Permissoes.Pode` — o papel do token mais as exceções da pessoa. É o mesmo cálculo
/// que os serviços e o painel usam.
/// ==============================================================</summary>
public static class Politicas
{
    /// <summary>Ler a lista de membros: o dono (tela Equipe) ou quem cuida dos cadastros (ligar um
    /// profissional ao login). O que cada um recebe é decidido no `ServicoEquipe`.</summary>
    public const string ListarEquipe = "ListarEquipe";

    public static void Registrar(AuthorizationOptions o)
    {
        o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        foreach (var gesto in Enum.GetValues<Permissao>())
            o.AddPolicy(gesto.ToString(), p => p.RequireAuthenticatedUser().AddRequirements(new ExigeGesto(gesto)));
        o.AddPolicy(ListarEquipe, p => p.RequireAuthenticatedUser()
            .AddRequirements(new ExigeUmDosGestos([Permissao.GerenciarEquipe, Permissao.GerenciarCadastros])));
    }
}

public sealed record ExigeGesto(Permissao Gesto) : IAuthorizationRequirement;

/// <summary>Basta um dos gestos.</summary>
public sealed record ExigeUmDosGestos(IReadOnlyList<Permissao> Gestos) : IAuthorizationRequirement;

/// <summary>Responde a política pelo CONTEXTO da requisição (papel do token + exceções conferidas),
/// e não por claim própria: as camadas não podem discordar.</summary>
public sealed class AvaliadorDeGesto(IContextoClinica contexto) : AuthorizationHandler<ExigeGesto>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ExigeGesto requisito)
    {
        if (contexto.Pode(requisito.Gesto)) context.Succeed(requisito);
        return Task.CompletedTask;
    }
}

/// <summary>O mesmo cálculo do `AvaliadorDeGesto`, para a política que aceita mais de um gesto.</summary>
public sealed class AvaliadorDeUmDosGestos(IContextoClinica contexto) : AuthorizationHandler<ExigeUmDosGestos>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ExigeUmDosGestos requisito)
    {
        if (requisito.Gestos.Any(contexto.Pode)) context.Succeed(requisito);
        return Task.CompletedTask;
    }
}
