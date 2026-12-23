using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Infra.Servicos;
using CareIn.Core.Servicos;
using CareIn.Tests.Infra;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 4, BLOCO 2: O PAINEL DE TV =====================
///
/// A TV entra só com o token do painel (nunca o slug do portal), mostra primeiro nome + inicial e o
/// profissional, e para de mostrar no instante em que o token é revogado.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class PainelTvHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Pac(long Id);
    private sealed record Consulta(long Id);
    private sealed record Painel(long Id, string Nome, string CriadoEm, string? UltimoAcessoEm, bool Ativo, string? RevogadoEm);
    private sealed record Link(long Id, string Nome, string? Token);
    private sealed record Criado(Painel Painel, string Token);
    private sealed record Chamada(string Chave, string Paciente, string Profissional, string Hora);
    private sealed record Tela(string Clinica, string Agora, Chamada? Atual, List<Chamada> Anteriores);

    private static string FusoDoMeioDia()
    {
        var d = 12 - DateTime.UtcNow.Hour;
        return d == 0 ? "Etc/GMT" : $"Etc/GMT{(d > 0 ? "-" : "+")}{Math.Abs(d)}";
    }

    private async Task<(Semente.ClinicaSemeada C, HttpClient Dono, string Hoje, long Prof)> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var fuso = FusoDoMeioDia();
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = $"Clínica {marca}", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia Rocha", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "06:00", fim = "20:00" })
        })).EnsureSuccessStatusCode();
        var hoje = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(fuso)));
        return (c, dono, hoje.ToString("yyyy-MM-dd"), p.Id);
    }

    private async Task<long> ChamarAsync(HttpClient dono, long prof, string nome, string inicio)
    {
        var pac = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome })).Content.ReadFromJsonAsync<Pac>())!;
        var r = await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = pac.Id, inicio });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<Consulta>())!.Id;
        (await dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
        (await dono.PostAsync($"/api/consultas/{id}/chamar", null)).EnsureSuccessStatusCode();
        return id;
    }

    private Task<HttpResponseMessage> TvAsync(string? token) => api.CreateClient().PostAsJsonAsync("/api/tv/chamadas", new { token });

    [Fact]
    public async Task A_TV_MOSTRA_SO_PRIMEIRO_NOME_E_INICIAL_E_O_PROFISSIONAL()
    {
        var (c, dono, hoje, prof) = await PreparaAsync("TvNome");
        var criado = (await (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV da recepção" })).Content.ReadFromJsonAsync<Criado>())!;
        Assert.True(criado.Painel.Ativo);
        Assert.Equal(48, criado.Token.Length);

        var vazia = (await (await TvAsync(criado.Token)).Content.ReadFromJsonAsync<Tela>())!;
        Assert.Null(vazia.Atual);

        await ChamarAsync(dono, prof, "Maria das Graças Souza", $"{hoje}T13:00");
        await Task.Delay(20);
        await ChamarAsync(dono, prof, "José Carlos Pereira", $"{hoje}T13:30");

        var r = await TvAsync(criado.Token);
        var json = await r.Content.ReadAsStringAsync();
        var tela = (await r.Content.ReadFromJsonAsync<Tela>())!;
        Assert.Equal($"Clínica TvNome", tela.Clinica);
        Assert.Equal("José P.", tela.Atual!.Paciente);
        Assert.Equal("Dra. Lia Rocha", tela.Atual.Profissional);
        Assert.Equal("Maria S.", Assert.Single(tela.Anteriores).Paciente);
        // O nome completo, o telefone e os ids nunca saem na resposta.
        Assert.DoesNotContain("Souza", json);
        Assert.DoesNotContain("Pereira", json);
        Assert.DoesNotContain("Graças", json);
        Assert.DoesNotContain("consultaId", json, StringComparison.OrdinalIgnoreCase);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        Assert.NotNull((await db.PaineisTv.SingleAsync(p => p.Id == criado.Painel.Id)).UltimoAcessoEm);
        Assert.NotEqual(criado.Token, (await db.PaineisTv.SingleAsync(p => p.Id == criado.Painel.Id)).TokenHash);
    }

    [Fact]
    public async Task TOKEN_REVOGADO_OU_INVALIDO_NAO_MOSTRA_NADA()
    {
        var (c, dono, hoje, prof) = await PreparaAsync("TvRevoga");
        var criado = (await (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV" })).Content.ReadFromJsonAsync<Criado>())!;
        await ChamarAsync(dono, prof, "Ana Lima", $"{hoje}T13:00");
        Assert.Equal(HttpStatusCode.OK, (await TvAsync(criado.Token)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await dono.DeleteAsync($"/api/paineis-tv/{criado.Painel.Id}")).StatusCode);
        var r = await TvAsync(criado.Token);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var corpo = await r.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal("Este painel não está ligado.", Assert.Single(corpo!, x => x.Key == "erro").Value);
        Assert.Single(corpo!);
        // Desligar a TV aberta é o caminho normal: o serviço responde nulo, sem lançar exceção.
        await using (var escopo = api.Services.CreateAsyncScope())
            Assert.Null(await escopo.ServiceProvider.GetRequiredService<IServicoTv>().ChamadasAsync(criado.Token, default));

        Assert.Equal(HttpStatusCode.NotFound, (await TvAsync("nao-existe")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TvAsync(null)).StatusCode);
        // O slug público do portal não abre a TV.
        Assert.Equal(HttpStatusCode.NotFound, (await TvAsync(c.Slug)).StatusCode);

        var lista = (await dono.GetFromJsonAsync<List<Painel>>("/api/paineis-tv"))!;
        Assert.False(Assert.Single(lista).Ativo);
    }

    [Fact]
    public async Task SO_QUEM_CONFIGURA_A_CLINICA_CRIA_E_REVOGA_E_OUTRA_CLINICA_E_404()
    {
        var (c, dono, _, _) = await PreparaAsync("TvGesto");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/paineis-tv")).StatusCode);

        var criado = (await (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV" })).Content.ReadFromJsonAsync<Criado>())!;
        var (_, outroDono, _, _) = await PreparaAsync("TvOutra");
        Assert.Equal(HttpStatusCode.NotFound, (await outroDono.DeleteAsync($"/api/paineis-tv/{criado.Painel.Id}")).StatusCode);
        Assert.Empty((await outroDono.GetFromJsonAsync<List<Painel>>("/api/paineis-tv"))!);

        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = " " })).StatusCode);
        for (var i = 0; i < 4; i++) (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = $"TV {i}" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "Sexta" })).StatusCode);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        Assert.Equal(5, await db.EventosAcesso.CountAsync(e => e.Acao == AcoesTrilha.PainelTvCriado));
    }

    [Fact]
    public async Task O_ENDERECO_DA_TV_APARECE_DE_NOVO_PARA_A_RECEPCAO_E_SOME_AO_REVOGAR()
    {
        var (c, dono, _, _) = await PreparaAsync("TvLink");
        var criado = (await (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV" })).Content.ReadFromJsonAsync<Criado>())!;
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        var r = await recepcao.GetAsync("/api/sala-de-espera/tvs");
        Assert.Equal("no-store", r.Headers.CacheControl?.ToString());
        var link = Assert.Single((await r.Content.ReadFromJsonAsync<List<Link>>())!);
        Assert.Equal((criado.Painel.Id, "TV", criado.Token), (link.Id, link.Nome, link.Token));
        Assert.Equal(HttpStatusCode.OK, (await TvAsync(link.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/sala-de-espera/tvs")).StatusCode);

        var (_, outroDono, _, _) = await PreparaAsync("TvLinkOutra");
        Assert.Empty((await outroDono.GetFromJsonAsync<List<Link>>("/api/sala-de-espera/tvs"))!);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        Assert.DoesNotContain(criado.Token, (await db.PaineisTv.AsNoTracking().SingleAsync()).TokenCifrado!);
        (await dono.DeleteAsync($"/api/paineis-tv/{criado.Painel.Id}")).EnsureSuccessStatusCode();
        Assert.Empty((await recepcao.GetFromJsonAsync<List<Link>>("/api/sala-de-espera/tvs"))!);
        Assert.Null((await db.PaineisTv.AsNoTracking().SingleAsync()).TokenCifrado);
    }

    [Fact]
    public async Task PAINEL_ANTIGO_SO_COM_HASH_GANHA_O_ENDERECO_QUANDO_A_TV_ABRE()
    {
        var (c, dono, _, _) = await PreparaAsync("TvAntiga");
        var criado = (await (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV" })).Content.ReadFromJsonAsync<Criado>())!;
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        await db.PaineisTv.ExecuteUpdateAsync(s => s.SetProperty(p => p.TokenCifrado, (string?)null));

        Assert.Null(Assert.Single((await dono.GetFromJsonAsync<List<Link>>("/api/sala-de-espera/tvs"))!).Token);
        Assert.Equal(HttpStatusCode.OK, (await TvAsync(criado.Token)).StatusCode);
        Assert.Equal(criado.Token, Assert.Single((await dono.GetFromJsonAsync<List<Link>>("/api/sala-de-espera/tvs"))!).Token);
    }

    [Fact]
    public async Task A_TV_DE_UMA_CLINICA_NAO_VE_AS_CHAMADAS_DA_OUTRA()
    {
        var (_, donoA, _, _) = await PreparaAsync("TvA");
        var (_, donoB, hojeB, profB) = await PreparaAsync("TvB");
        var tvA = (await (await donoA.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV" })).Content.ReadFromJsonAsync<Criado>())!;
        await ChamarAsync(donoB, profB, "Bia Costa", $"{hojeB}T13:00");
        var tela = (await (await TvAsync(tvA.Token)).Content.ReadFromJsonAsync<Tela>())!;
        Assert.Null(tela.Atual);
        Assert.Empty(tela.Anteriores);
    }

    [Theory]
    [InlineData("Maria das Graças Souza", "Maria S.")]
    [InlineData("José", "José")]
    [InlineData("  ana   lima ", "ana L.")]
    public void NOME_CURTO(string nome, string esperado) => Assert.Equal(esperado, ServicoTv.NomeCurto(nome));
}
