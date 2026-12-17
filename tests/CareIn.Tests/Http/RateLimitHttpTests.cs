using System.Net.Http.Json;
using System.Net;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>API com o limite de login BAIXO, numa instância só dela (o rate limiter é por
/// instância): as outras classes rodam sem limite e não interferem aqui.</summary>
public sealed class ApiComLimiteDeLogin() : ApiDeTeste(new() { ["RateLimit:LoginPorMinuto"] = "3" });

[Collection("banco")]
public sealed class RateLimitHttpTests(ApiComLimiteDeLogin api) : IClassFixture<ApiComLimiteDeLogin>
{
    [Fact]
    public async Task TODA_TENTATIVA_DE_LOGIN_CONTA_E_A_QUARTA_NO_MINUTO_E_429()
    {
        var a = await Semente.ClinicaAsync("Limite");

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(a.Dono.Email, "senha-errada-123")).StatusCode);

        // Até com a senha certa: o balde é por IP e já esgotou.
        var resp = await api.LoginAsync(a.Dono.Email, Semente.SenhaPadrao);
        Assert.Equal(HttpStatusCode.TooManyRequests, resp.StatusCode);
        Assert.True(resp.Headers.Contains("Retry-After"));
        Assert.Contains("Muitas tentativas", await resp.Content.ReadAsStringAsync());
    }
}

public sealed class ApiComLimiteDeConvite() : ApiDeTeste(new() { ["RateLimit:ConvitePorMinuto"] = "3" });

/// <summary>O link do convite tem balde próprio: esgota sozinho, e não come o login.</summary>
[Collection("banco")]
public sealed class RateLimitConviteHttpTests(ApiComLimiteDeConvite api) : IClassFixture<ApiComLimiteDeConvite>
{
    [Fact]
    public async Task CONVITE_ESGOTA_NO_PROPRIO_BALDE_SEM_BARRAR_O_LOGIN()
    {
        var c = await Semente.ClinicaAsync("LimiteConvite");
        var anonimo = api.CreateClient();
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.NotFound,
                (await anonimo.PostAsJsonAsync("/api/convite/consultar", new { token = "inexistente" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await anonimo.PostAsJsonAsync("/api/convite/consultar", new { token = "inexistente" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.LoginAsync(c.Dono.Email, Semente.SenhaPadrao)).StatusCode);
    }
}
