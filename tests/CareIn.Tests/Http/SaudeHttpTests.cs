using System.Net;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>Bloco 6: o `/health` é anônimo e diz só o estado — o motivo fica no log.</summary>
[Collection("banco")]
public sealed class SaudeHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    [Fact]
    public async Task HEALTH_RESPONDE_SEM_LOGIN_E_SEM_DETALHE()
    {
        var resp = await api.CreateClient().GetAsync("/health");
        var corpo = await resp.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Contains(corpo, new[] { "Healthy", "Degraded" });
    }
}
