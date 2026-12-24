using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Seguranca;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>O link de nova senha que o dono gera: uma vez, por uma hora, só da equipe dele, e com quem
/// gerou e quando foi usado no histórico.</summary>
[Collection("banco")]
public sealed class NovaSenhaHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private const string Nova = "senha-criada-pelo-link";
    private sealed record Link(long UsuarioId, string Token, DateTime ExpiraEm);
    private sealed record LinkDoOperador(long UsuarioId, string Token, string ExpiraEm);
    private sealed record Acesso(long UsuarioId, string Situacao, string Texto, DateTime Quando, DateTime? FimEm);
    private sealed record Historico(List<Acesso> Acessos);

    private static async Task<Link> GerarAsync(HttpClient dono, long id)
    {
        var r = await dono.PostAsync($"/api/equipe/{id}/nova-senha", null);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Link>())!;
    }

    private Task<HttpResponseMessage> UsarAsync(string token, string senha = Nova) =>
        api.CreateClient().PostAsJsonAsync("/api/nova-senha/criar", new { token, senha });
    private async Task<HttpStatusCode> ConsultarAsync(string token) =>
        (await api.CreateClient().PostAsJsonAsync("/api/nova-senha/consultar", new { token })).StatusCode;

    [Fact]
    public async Task O_LINK_CRIA_A_SENHA_UMA_VEZ_DESTRAVA_O_LOGIN_E_ENCERRA_A_SESSAO()
    {
        var c = await Semente.ClinicaAsync("NovaSenha");
        var dono = await api.ComoAsync(c.Dono.Email);
        var aberta = await api.ComoAsync(c.Recepcionista.Email);
        for (var i = 0; i < PoliticaLogin.MaxFalhasConsecutivas; i++) await api.LoginAsync(c.Recepcionista.Email, "esqueci-a-senha");

        var link = await GerarAsync(dono, c.Recepcionista.Id);
        Assert.InRange(link.ExpiraEm, DateTime.UtcNow.AddMinutes(55), DateTime.UtcNow.AddMinutes(61));
        Assert.Equal(HttpStatusCode.OK, (await aberta.GetAsync("/api/auth/eu")).StatusCode); // gerar não derruba ninguém

        var consulta = await api.CreateClient().PostAsJsonAsync("/api/nova-senha/consultar", new { token = link.Token });
        var corpo = await consulta.Content.ReadAsStringAsync();
        Assert.Contains(c.Recepcionista.Email, corpo);
        Assert.DoesNotContain("pbkdf2", corpo);

        Assert.Equal(HttpStatusCode.BadRequest, (await UsarAsync(link.Token, "curta")).StatusCode); // não gasta o link
        Assert.Equal(HttpStatusCode.NoContent, (await UsarAsync(link.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UsarAsync(link.Token, "outra-senha-qualquer")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await ConsultarAsync(link.Token));

        Assert.Equal(HttpStatusCode.Unauthorized, (await aberta.GetAsync("/api/auth/eu")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(c.Recepcionista.Email, Semente.SenhaPadrao)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.LoginAsync(c.Recepcionista.Email, Nova)).StatusCode); // mesmo travado antes

        var h = (await dono.GetFromJsonAsync<Historico>($"/api/acessos?usuarioId={c.Recepcionista.Id}"))!;
        var gerado = Assert.Single(h.Acessos, a => a.Situacao == "link_gerado");
        var usado = Assert.Single(h.Acessos, a => a.Situacao == "link_usado");
        Assert.Contains($"gerado por {c.Dono.Nome}: usado", gerado.Texto);
        Assert.Contains(c.Dono.Nome, usado.Texto);
        Assert.Equal(usado.Quando, gerado.FimEm);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        Assert.NotEqual(link.Token, (await db.LinksNovaSenha.SingleAsync()).TokenHash);
    }

    [Fact]
    public async Task OPERADOR_GERA_SO_PARA_O_DONO_E_O_HISTORICO_DIZ_QUE_FOI_O_SUPORTE()
    {
        var c = await Semente.ClinicaAsync("NovaOper");
        var outra = await Semente.ClinicaAsync("NovaOper2");
        var aberta = await api.ComoAsync(c.Dono.Email);
        async Task<HttpResponseMessage> Gerar(long clinica, long usuario, string? chave = ApiDeTeste.ChaveAdmin)
        {
            var p = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/operador/clinicas/{clinica}/usuarios/{usuario}/nova-senha");
            if (chave is not null) p.Headers.Add("X-Chave-Admin", chave);
            return await api.CreateClient().SendAsync(p);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await Gerar(c.Id, c.Dono.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Gerar(c.Id, c.Dono.Id, "errada")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Gerar(c.Id, c.Recepcionista.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Gerar(c.Id, c.Medico.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Gerar(c.Id, outra.Dono.Id)).StatusCode);

        var primeiro = (await (await Gerar(c.Id, c.Dono.Id)).Content.ReadFromJsonAsync<LinkDoOperador>())!;
        var r = await Gerar(c.Id, c.Dono.Id);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl!.NoStore);
        var link = (await r.Content.ReadFromJsonAsync<LinkDoOperador>())!;
        Assert.Equal(HttpStatusCode.NotFound, await ConsultarAsync(primeiro.Token)); // gerar outro cancela o anterior
        Assert.Equal(HttpStatusCode.OK, (await aberta.GetAsync("/api/auth/eu")).StatusCode); // gerar não derruba
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
        {
            var pendente = await db.LinksNovaSenha.SingleAsync(l => l.CanceladoEm == null);
            Assert.Null(pendente.CriadoPor);
            Assert.InRange(pendente.ExpiraEm, DateTime.UtcNow.AddMinutes(55), DateTime.UtcNow.AddMinutes(61));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await UsarAsync(link.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UsarAsync(link.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await aberta.GetAsync("/api/auth/eu")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(c.Dono.Email, Semente.SenhaPadrao)).StatusCode);

        var h = (await api.ComToken(await api.TokenAsync(c.Dono.Email, Nova)).GetFromJsonAsync<Historico>("/api/acessos"))!;
        Assert.Contains(h.Acessos, a => a.Situacao == "link_gerado" && a.Texto.Contains("pelo suporte do CareIn: usado"));
        Assert.Contains(h.Acessos, a => a.Situacao == "link_usado" && a.Texto.Contains("o suporte do CareIn gerou"));

        var detalhe = new HttpRequestMessage(HttpMethod.Get, $"/api/admin/operador/clinicas/{c.Id}");
        detalhe.Headers.Add("X-Chave-Admin", ApiDeTeste.ChaveAdmin);
        var corpo = await (await api.CreateClient().SendAsync(detalhe)).Content.ReadAsStringAsync();
        Assert.Contains("link_nova_senha_gerado", corpo);
        Assert.DoesNotContain(link.Token, corpo);

        // Clínica bloqueada: nem gera, nem usa.
        var preso = (await (await Gerar(outra.Id, outra.Dono.Id)).Content.ReadFromJsonAsync<LinkDoOperador>())!;
        var bloqueio = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/operador/clinicas/{outra.Id}/bloqueio") { Content = JsonContent.Create(new { motivo = "teste" }) };
        bloqueio.Headers.Add("X-Chave-Admin", ApiDeTeste.ChaveAdmin);
        (await api.CreateClient().SendAsync(bloqueio)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Gerar(outra.Id, outra.Dono.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UsarAsync(preso.Token)).StatusCode);
    }

    [Fact]
    public async Task DOIS_USOS_NO_MESMO_INSTANTE_SO_UM_PASSA()
    {
        var c = await Semente.ClinicaAsync("NovaCorrida");
        var link = await GerarAsync(await api.ComoAsync(c.Dono.Email), c.Medico.Id);
        var r = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => UsarAsync(link.Token, $"senha-numero-{i}-x")));
        Assert.Equal(1, r.Count(x => x.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(5, r.Count(x => x.StatusCode == HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task LINK_NOVO_PRAZO_TROCA_DE_SENHA_E_DESATIVACAO_MATAM_O_ANTERIOR()
    {
        var c = await Semente.ClinicaAsync("NovaMorre");
        var dono = await api.ComoAsync(c.Dono.Email);

        var primeiro = await GerarAsync(dono, c.Medico.Id);
        var segundo = await GerarAsync(dono, c.Medico.Id);
        Assert.Equal(HttpStatusCode.NotFound, await ConsultarAsync(primeiro.Token));
        Assert.Equal(HttpStatusCode.OK, await ConsultarAsync(segundo.Token));

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
            await db.LinksNovaSenha.ExecuteUpdateAsync(s => s.SetProperty(l => l.ExpiraEm, DateTime.UtcNow.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.NotFound, await ConsultarAsync(segundo.Token));
        Assert.Equal(HttpStatusCode.NotFound, (await UsarAsync(segundo.Token)).StatusCode);

        var terceiro = await GerarAsync(dono, c.Medico.Id);
        var medico = await api.ComoAsync(c.Medico.Email);
        (await medico.PostAsJsonAsync("/api/auth/senha", new { senhaAtual = Semente.SenhaPadrao, novaSenha = Nova })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, await ConsultarAsync(terceiro.Token));

        var quarto = await GerarAsync(dono, c.Medico.Id);
        (await dono.PutAsJsonAsync($"/api/equipe/{c.Medico.Id}/ativo", new { ativo = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await UsarAsync(quarto.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync($"/api/equipe/{c.Medico.Id}/nova-senha", null)).StatusCode);
        (await dono.PutAsJsonAsync($"/api/equipe/{c.Medico.Id}/ativo", new { ativo = true })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, await ConsultarAsync(quarto.Token)); // reativar não ressuscita
    }

    [Fact]
    public async Task SO_O_DONO_GERA_SO_DA_CLINICA_DELE_E_NAO_PARA_SI()
    {
        var c = await Semente.ClinicaAsync("NovaDono");
        var outra = await Semente.ClinicaAsync("NovaOutra");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PostAsync($"/api/equipe/{c.Medico.Id}/nova-senha", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dono.PostAsync($"/api/equipe/{outra.Medico.Id}/nova-senha", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync($"/api/equipe/{c.Dono.Id}/nova-senha", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await ConsultarAsync("inventado"));

        var convite = await (await dono.PostAsJsonAsync("/api/equipe/convites",
            new { nome = "Nova", email = $"n{Guid.NewGuid():N}@teste.local", papel = "medico" })).Content.ReadFromJsonAsync<Link>();
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync($"/api/equipe/{convite!.UsuarioId}/nova-senha", null)).StatusCode);
    }
}
