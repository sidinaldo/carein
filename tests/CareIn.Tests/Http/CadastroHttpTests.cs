using System.Net;
using System.Net.Http.Json;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

public sealed class ApiSemCadastro() : ApiDeTeste(new() { ["Cadastro:ChaveAdministracao"] = "" });

[Collection("banco")]
public sealed class CadastroHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private static object Nova(string slug, string email) => new
    {
        nome = "Clínica Nova", slug, nomeDono = "Dona Nova", emailDono = email, senhaDono = "senha-longa-123"
    };

    private static HttpRequestMessage Pedido(string? chave, object corpo)
    {
        var p = new HttpRequestMessage(HttpMethod.Post, "/api/admin/clinicas") { Content = JsonContent.Create(corpo) };
        if (chave is not null) p.Headers.Add("X-Chave-Admin", chave);
        return p;
    }

    [Fact]
    public async Task CRIA_CLINICA_COM_A_CHAVE_E_O_DONO_ENTRA()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        var email = $"dona.{sufixo}@teste.local";
        var c = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(Pedido(null, Nova($"nova-{sufixo}", email)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(Pedido("errada", Nova($"nova-{sufixo}", email)))).StatusCode);

        var criada = await c.SendAsync(Pedido(ApiDeTeste.ChaveAdmin, Nova($"nova-{sufixo}", email)));
        Assert.Equal(HttpStatusCode.Created, criada.StatusCode);

        var login = await api.LoginAsync(email, "senha-longa-123");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var corpo = await login.Content.ReadAsStringAsync();
        Assert.Contains("\"papel\":\"dono\"", corpo);
        Assert.Contains("America/Fortaleza", corpo);

        // Mesmo endereço de novo: conflito, com frase.
        var repetida = await c.SendAsync(Pedido(ApiDeTeste.ChaveAdmin, Nova($"nova-{sufixo}", $"outra.{sufixo}@teste.local")));
        Assert.Equal(HttpStatusCode.Conflict, repetida.StatusCode);
    }

    [Fact]
    public async Task ENTRADA_INVALIDA_VOLTA_400_COM_FRASE()
    {
        var c = api.CreateClient();
        var resp = await c.SendAsync(Pedido(ApiDeTeste.ChaveAdmin, Nova("Com Espaço", "x@teste.local")));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Contains("\"erro\"", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SEM_CHAVE_CONFIGURADA_A_ROTA_NAO_EXISTE()
    {
        await using var semCadastro = new ApiSemCadastro();
        var resp = await semCadastro.CreateClient().SendAsync(Pedido("qualquer", Nova("x-y", "x@teste.local")));
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }
}
