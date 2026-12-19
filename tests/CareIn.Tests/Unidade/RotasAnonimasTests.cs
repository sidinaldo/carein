using System.Reflection;
using CareIn.Api.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Tests.Unidade;

/// <summary>Rota anônima não tem balde global (ele é por usuário). Toda `[AllowAnonymous]` precisa
/// de `[EnableRateLimiting]` — senão vira porta sem teto. Lição do Nexora (OPE-1).</summary>
public sealed class RotasAnonimasTests
{
    [Fact]
    public void TODA_ROTA_ANONIMA_TEM_RATE_LIMIT()
    {
        var acoes = typeof(AuthController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(m => (Controller: t, Metodo: m)))
            .ToList();
        Assert.NotEmpty(acoes);

        var semLimite = acoes
            .Where(a => a.Metodo.GetCustomAttribute<AllowAnonymousAttribute>() is not null
                        || a.Controller.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
            .Where(a => a.Metodo.GetCustomAttribute<EnableRateLimitingAttribute>() is null
                        && a.Controller.GetCustomAttribute<EnableRateLimitingAttribute>() is null)
            .Select(a => $"{a.Controller.Name}.{a.Metodo.Name}")
            .ToList();

        Assert.True(semLimite.Count == 0, "Rotas anônimas sem rate limit: " + string.Join(", ", semLimite));
    }

    [Fact]
    public void TODO_HUB_ANONIMO_TEM_RATE_LIMIT()
    {
        var hubs = typeof(AuthController).Assembly.GetTypes()
            .Where(t => typeof(Microsoft.AspNetCore.SignalR.Hub).IsAssignableFrom(t) && !t.IsAbstract).ToList();
        Assert.Contains(hubs, h => h.Name == "HubTv");
        var semLimite = hubs
            .Where(h => h.GetCustomAttribute<AllowAnonymousAttribute>() is not null && h.GetCustomAttribute<EnableRateLimitingAttribute>() is null)
            .Select(h => h.Name).ToList();
        Assert.True(semLimite.Count == 0, "Hubs anônimos sem rate limit: " + string.Join(", ", semLimite));
    }
}
