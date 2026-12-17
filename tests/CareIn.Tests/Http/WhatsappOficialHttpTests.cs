using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>A chave do oficial pela API: só o operador (chave de administração) a muda; a clínica a
/// enxerga em `api/auth/eu`, e nem o dono tem rota para mudá-la.</summary>
[Collection("banco")]
public sealed class WhatsappOficialHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private static HttpRequestMessage Pedido(long clinicaId, bool liberado, string? chave)
    {
        var p = new HttpRequestMessage(HttpMethod.Put, $"/api/admin/clinicas/{clinicaId}/whatsapp-oficial")
        {
            Content = JsonContent.Create(new { liberado })
        };
        if (chave is not null) p.Headers.Add("X-Chave-Admin", chave);
        return p;
    }

    private static async Task<bool> EstadoVistoPelaClinicaAsync(HttpClient cliente)
    {
        var eu = await cliente.GetFromJsonAsync<JsonElement>("/api/auth/eu");
        return eu.GetProperty("clinica").GetProperty("whatsappOficialLiberado").GetBoolean();
    }

    [Fact]
    public async Task SO_O_OPERADOR_LIGA_E_A_CLINICA_ENXERGA()
    {
        var a = await Semente.ClinicaAsync("HttpOfi");
        var dono = await api.ComoAsync(a.Dono.Email);
        Assert.False(await EstadoVistoPelaClinicaAsync(dono));

        // O dono, com o token dele e sem a chave do operador, não liga.
        var peloDono = await dono.SendAsync(Pedido(a.Id, true, null));
        Assert.Equal(HttpStatusCode.Unauthorized, peloDono.StatusCode);
        var chaveErrada = await dono.SendAsync(Pedido(a.Id, true, "chave-errada"));
        Assert.Equal(HttpStatusCode.Unauthorized, chaveErrada.StatusCode);
        Assert.False(await EstadoVistoPelaClinicaAsync(dono));

        // O operador liga.
        var ligado = await api.CreateClient().SendAsync(Pedido(a.Id, true, ApiDeTeste.ChaveAdmin));
        Assert.Equal(HttpStatusCode.OK, ligado.StatusCode);
        var corpo = await ligado.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(corpo.GetProperty("liberado").GetBoolean());
        Assert.True(await EstadoVistoPelaClinicaAsync(dono));

        // E desliga.
        await api.CreateClient().SendAsync(Pedido(a.Id, false, ApiDeTeste.ChaveAdmin));
        Assert.False(await EstadoVistoPelaClinicaAsync(dono));
    }

    [Fact]
    public async Task CLINICA_QUE_NAO_EXISTE_E_404()
    {
        var resp = await api.CreateClient().SendAsync(Pedido(long.MaxValue, true, ApiDeTeste.ChaveAdmin));
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }
}
