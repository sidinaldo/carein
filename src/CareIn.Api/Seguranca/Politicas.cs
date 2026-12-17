using CareIn.Core.Entidades;
using Microsoft.AspNetCore.Authorization;

namespace CareIn.Api.Seguranca;

/// <summary>As políticas de rota. Toda rota exige login por padrão (FallbackPolicy): rota nova
/// esquecida sem atributo nasce FECHADA, nunca aberta.</summary>
public static class Politicas
{
    public const string SoDono = "so-dono";

    public static void Registrar(AuthorizationOptions o)
    {
        o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        o.AddPolicy(SoDono, p => p.RequireAuthenticatedUser().RequireRole(Papeis.Dono));
    }
}
