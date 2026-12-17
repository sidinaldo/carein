using CareIn.Core.Entidades;
using Microsoft.AspNetCore.Authorization;

namespace CareIn.Api.Seguranca;

/// <summary>As políticas de rota. Toda rota exige login por padrão (FallbackPolicy): rota nova
/// esquecida sem atributo nasce FECHADA, nunca aberta.</summary>
public static class Politicas
{
    public const string SoDono = "so-dono";

    /// <summary>A caixa de conversas: quem atende o paciente (dono e recepcionista). O médico fica de
    /// fora nesta fase — a conversa é da recepção.</summary>
    public const string Recepcao = "recepcao";

    public static void Registrar(AuthorizationOptions o)
    {
        o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        o.AddPolicy(SoDono, p => p.RequireAuthenticatedUser().RequireRole(Papeis.Dono));
        o.AddPolicy(Recepcao, p => p.RequireAuthenticatedUser().RequireRole(Papeis.Dono, Papeis.Recepcionista));
    }
}
