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
    public static void Registrar(AuthorizationOptions o)
    {
        o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        foreach (var gesto in Enum.GetValues<Permissao>())
            o.AddPolicy(gesto.ToString(), p => p.RequireAuthenticatedUser().AddRequirements(new ExigeGesto(gesto)));
    }
}

public sealed record ExigeGesto(Permissao Gesto) : IAuthorizationRequirement;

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
