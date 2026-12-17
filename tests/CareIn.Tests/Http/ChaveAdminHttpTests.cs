using System.Net;
using System.Net.Http.Json;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>Balde de operador BAIXO, numa instância só dela (o rate limiter é por instância).</summary>
public sealed class ApiComLimiteDeAdmin() : ApiDeTeste(new() { ["RateLimit:AdminPorHora"] = "2" });

/// <summary>A chave do operador (`X-Chave-Admin`) como segredo: a recusa não a ecoa, e a rota do
/// operador tem balde próprio — toda tentativa conta, e não gasta o balde de criar clínica.</summary>
[Collection("banco")]
public sealed class ChaveAdminHttpTests(ApiComLimiteDeAdmin api) : IClassFixture<ApiComLimiteDeAdmin>
{
    private static HttpRequestMessage Pedido(long clinicaId, string chave)
    {
        var p = new HttpRequestMessage(HttpMethod.Put, $"/api/admin/clinicas/{clinicaId}/whatsapp-oficial")
        {
            Content = JsonContent.Create(new { liberado = true })
        };
        p.Headers.Add("X-Chave-Admin", chave);
        return p;
    }

    [Fact]
    public async Task A_RECUSA_NAO_ECOA_A_CHAVE_E_A_TERCEIRA_TENTATIVA_NA_HORA_E_429()
    {
        var a = await Semente.ClinicaAsync("AdminLimite");
        var cliente = api.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            var tentativa = "tentativa-de-chave-" + i;
            var resp = await cliente.SendAsync(Pedido(a.Id, tentativa));
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            var corpo = await resp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(tentativa, corpo);
            Assert.DoesNotContain(ApiDeTeste.ChaveAdmin, corpo);
        }

        // Até com a chave certa: o balde é por IP e já esgotou.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await cliente.SendAsync(Pedido(a.Id, ApiDeTeste.ChaveAdmin))).StatusCode);
    }
}
