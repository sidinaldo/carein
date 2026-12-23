using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>A tela de conexões pela API: só o dono mexe no número; o oficial sem a chave do
/// operador é 403 com o motivo; a conexão de outra clínica é 404; os alertas do operador só com a
/// chave dele.</summary>
[Collection("banco")]
public sealed class ConexoesHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    [Fact]
    public async Task SO_O_DONO_MEXE_NAS_CONEXOES()
    {
        var a = await Semente.ClinicaAsync("HttpConDono");
        var recepcao = await api.ComoAsync(a.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/conexoes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await recepcao.PostAsJsonAsync("/api/conexoes", new { nome = "Recepção" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/conexoes")).StatusCode);

        var dono = await api.ComoAsync(a.Dono.Email);
        var criada = await dono.PostAsJsonAsync("/api/conexoes", new { nome = "Recepção" });
        Assert.Equal(HttpStatusCode.Created, criada.StatusCode);

        var lista = await dono.GetFromJsonAsync<JsonElement>("/api/conexoes");
        var item = Assert.Single(lista.GetProperty("itens").EnumerateArray());
        Assert.Equal("evolution", item.GetProperty("canal").GetString());
        Assert.False(lista.GetProperty("oficialLiberado").GetBoolean());
        Assert.False(lista.GetProperty("templatesVisiveis").GetBoolean());
        // O teste roda sem Evolution: a lista diz isso, e a tela explica em vez de errar.
        Assert.False(lista.GetProperty("qrConfigurado").GetBoolean());
    }

    [Fact]
    public async Task SEM_EVOLUTION_A_CHAMADA_E_RECUSA_ESPERADA_NUNCA_REDE_NEM_500()
    {
        using var http = new HttpClient(new CareIn.Infra.Evolution.EvolutionDesligada { InnerHandler = new HttpClientHandler() })
        { BaseAddress = new Uri("http://evolution-nao-configurada.invalid/") };
        var erro = await Assert.ThrowsAsync<CareIn.Core.Servicos.RegraDeNegocioException>(() => http.GetAsync("instance/fetchInstances"));
        Assert.Equal(CareIn.Infra.Evolution.EvolutionDesligada.Mensagem, erro.Message);
    }

    [Fact]
    public async Task OFICIAL_SEM_A_CHAVE_DO_OPERADOR_E_403_COM_O_MOTIVO()
    {
        var a = await Semente.ClinicaAsync("HttpConOfi");
        var dono = await api.ComoAsync(a.Dono.Email);

        var resp = await dono.PostAsJsonAsync("/api/conexoes", new
        {
            nome = "Oficial", canal = "cloud_api", phoneNumberId = "111", wabaId = "222",
            accessToken = "token-que-nao-pode-voltar", appSecret = "segredo-que-nao-pode-voltar"
        });
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        var corpo = await resp.Content.ReadAsStringAsync();
        Assert.Contains("\"erro\"", corpo);
        Assert.DoesNotContain("token-que-nao-pode-voltar", corpo);
    }

    [Fact]
    public async Task CONEXAO_DE_OUTRA_CLINICA_E_404()
    {
        var a = await Semente.ClinicaAsync("HttpConIsoA");
        var b = await Semente.ClinicaAsync("HttpConIsoB");
        var donoA = await api.ComoAsync(a.Dono.Email);
        var criada = await donoA.PostAsJsonAsync("/api/conexoes", new { nome = "Da A" });
        var id = (await criada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var donoB = await api.ComoAsync(b.Dono.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/conexoes/{id}/status")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.DeleteAsync($"/api/conexoes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await donoB.PutAsJsonAsync($"/api/conexoes/{id}", new { nome = "Minha" })).StatusCode);
    }

    [Fact]
    public async Task ALERTAS_DO_OPERADOR_SO_COM_A_CHAVE()
    {
        var a = await Semente.ClinicaAsync("HttpConAlerta");
        var dono = await api.ComoAsync(a.Dono.Email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await dono.GetAsync("/api/admin/whatsapp/alertas")).StatusCode);

        var pedido = new HttpRequestMessage(HttpMethod.Get, "/api/admin/whatsapp/alertas");
        pedido.Headers.Add("X-Chave-Admin", ApiDeTeste.ChaveAdmin);
        var resp = await api.CreateClient().SendAsync(pedido);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var corpo = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, corpo.GetProperty("criticos").ValueKind);
        Assert.Equal(JsonValueKind.Array, corpo.GetProperty("soLid").ValueKind);
    }

    [Fact]
    public async Task O_TETO_SO_MUDA_COM_A_CHAVE_DO_OPERADOR()
    {
        var a = await Semente.ClinicaAsync("HttpConTeto");
        var dono = await api.ComoAsync(a.Dono.Email);
        HttpRequestMessage Pedido(string? chave)
        {
            var p = new HttpRequestMessage(HttpMethod.Put, $"/api/admin/clinicas/{a.Id}/limite-conexoes")
            {
                Content = JsonContent.Create(new { limite = 8, motivo = "cliente antigo" })
            };
            if (chave is not null) p.Headers.Add("X-Chave-Admin", chave);
            return p;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await dono.SendAsync(Pedido(null))).StatusCode);
        Assert.Equal(5, (await dono.GetFromJsonAsync<JsonElement>("/api/conexoes")).GetProperty("limite").GetInt32());

        var ok = await api.CreateClient().SendAsync(Pedido(ApiDeTeste.ChaveAdmin));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(8, (await dono.GetFromJsonAsync<JsonElement>("/api/conexoes")).GetProperty("limite").GetInt32());

        // Voltar ao do plano apaga o ajuste: a clínica segue o plano de novo (piloto: 5).
        async Task<HttpResponseMessage> Mudar(object corpo)
        {
            var p = new HttpRequestMessage(HttpMethod.Put, $"/api/admin/clinicas/{a.Id}/limite-conexoes") { Content = JsonContent.Create(corpo) };
            p.Headers.Add("X-Chave-Admin", ApiDeTeste.ChaveAdmin);
            return await api.CreateClient().SendAsync(p);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Mudar(new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Mudar(new { limite = 9 })).StatusCode);   // sem motivo
        Assert.Equal(HttpStatusCode.BadRequest, (await Mudar(new { limite = 3, voltarAoPlano = true })).StatusCode);
        var volta = await (await Mudar(new { voltarAoPlano = true })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((5, true), (volta.GetProperty("limite").GetInt32(), volta.GetProperty("doPlano").GetBoolean()));
        Assert.Equal(5, (await dono.GetFromJsonAsync<JsonElement>("/api/conexoes")).GetProperty("limite").GetInt32());
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.Null((await db.Clinicas.IgnoreQueryFilters().SingleAsync(c => c.Id == a.Id)).LimiteConexoes);
    }
}
