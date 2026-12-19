using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using CareIn.Tests.Infra;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace CareIn.Tests.Http;

/// <summary>===================== A TV AO VIVO =====================
///
/// Chamar, encerrar e check-in avisam a TV da MESMA clínica na hora; o aviso não leva dado; o token
/// vai no corpo de `Entrar` (nunca na URL); token errado não entra em grupo nenhum e a conexão não
/// tem segunda chance; painel revogado sai do grupo e recebe `desligado`.
/// ======================================================================</summary>
[Collection("banco")]
public sealed class TvAoVivoHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Pac(long Id);
    private sealed record Consulta(long Id);
    private sealed record Painel(long Id);
    private sealed record Criado(Painel Painel, string Token);

    private sealed class TvOuvinte : IAsyncDisposable
    {
        public HubConnection Conexao { get; }
        public Channel<string> Mudou { get; } = Channel.CreateUnbounded<string>();
        public Channel<bool> Desligado { get; } = Channel.CreateUnbounded<bool>();
        public List<string> Urls { get; } = [];

        public TvOuvinte(ApiDeTeste api)
        {
            Conexao = new HubConnectionBuilder()
                .WithUrl(new Uri(api.Server.BaseAddress, "/hub/tv"), o =>
                {
                    o.HttpMessageHandlerFactory = _ => new Espiao(api.Server.CreateHandler(), Urls);
                    o.Transports = HttpTransportType.LongPolling;
                })
                .Build();
            // O aviso chega sem argumento nenhum: se viesse algum dado, o handler de zero argumentos não casaria.
            Conexao.On(HubTvNomes.Mudou, () => Mudou.Writer.TryWrite("tv"));
            Conexao.On(HubTvNomes.Desligado, () => Desligado.Writer.TryWrite(true));
        }

        public async ValueTask DisposeAsync() => await Conexao.DisposeAsync();
    }

    private static class HubTvNomes { public const string Mudou = "tv"; public const string Desligado = "desligado"; }

    /// <summary>Guarda as URLs pedidas: o token nunca pode aparecer nelas.</summary>
    private sealed class Espiao(HttpMessageHandler interno, List<string> urls) : DelegatingHandler(interno)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (urls) urls.Add(request.RequestUri!.ToString());
            return base.SendAsync(request, ct);
        }
    }

    private static async Task<T?> EsperarAsync<T>(Channel<T> canal, int ms = 5000)
    {
        using var cts = new CancellationTokenSource(ms);
        try { return await canal.Reader.ReadAsync(cts.Token); }
        catch (OperationCanceledException) { return default; }
    }

    private static string FusoDoMeioDia()
    {
        var d = 12 - DateTime.UtcNow.Hour;
        return d == 0 ? "Etc/GMT" : $"Etc/GMT{(d > 0 ? "-" : "+")}{Math.Abs(d)}";
    }

    private async Task<(HttpClient Dono, string Hoje, long Prof, string Token, long PainelId)> PreparaAsync(string marca)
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
        var criado = (await (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV da recepção" })).Content.ReadFromJsonAsync<Criado>())!;
        return (dono, hoje.ToString("yyyy-MM-dd"), p.Id, criado.Token, criado.Painel.Id);
    }

    private static async Task<long> MarcarAsync(HttpClient dono, long prof, string nome, string inicio)
    {
        var pac = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome })).Content.ReadFromJsonAsync<Pac>())!;
        var r = await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = pac.Id, inicio });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Consulta>())!.Id;
    }

    [Fact]
    public async Task CHECKIN_CHAMAR_E_ENCERRAR_AVISAM_SO_A_TV_DA_MESMA_CLINICA_SEM_DADO()
    {
        var a = await PreparaAsync("TvVivoA");
        var b = await PreparaAsync("TvVivoB");
        await using var tvA = new TvOuvinte(api);
        await using var tvB = new TvOuvinte(api);
        await Task.WhenAll(tvA.Conexao.StartAsync(), tvB.Conexao.StartAsync());
        Assert.True(await tvA.Conexao.InvokeAsync<bool>("Entrar", a.Token));
        Assert.True(await tvB.Conexao.InvokeAsync<bool>("Entrar", b.Token));

        var id = await MarcarAsync(a.Dono, a.Prof, "Maria das Graças Souza", $"{a.Hoje}T13:00");
        (await a.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
        Assert.Equal("tv", await EsperarAsync(tvA.Mudou));
        (await a.Dono.PostAsync($"/api/consultas/{id}/chamar", null)).EnsureSuccessStatusCode();
        Assert.Equal("tv", await EsperarAsync(tvA.Mudou));
        (await a.Dono.PostAsync($"/api/consultas/{id}/finalizar", null)).EnsureSuccessStatusCode();
        Assert.Equal("tv", await EsperarAsync(tvA.Mudou));

        // A TV da outra clínica não recebe nada.
        Assert.Null(await EsperarAsync(tvB.Mudou, 800));
        // O token nunca foi para a URL (negociação nem transporte).
        Assert.NotEmpty(tvA.Urls);
        Assert.All(tvA.Urls, u => Assert.DoesNotContain(a.Token, u));
    }

    [Fact]
    public async Task TOKEN_ERRADO_NAO_ENTRA_E_A_CONEXAO_NAO_TEM_SEGUNDA_CHANCE()
    {
        var a = await PreparaAsync("TvVivoErrado");
        await using var tv = new TvOuvinte(api);
        await tv.Conexao.StartAsync();
        Assert.False(await tv.Conexao.InvokeAsync<bool>("Entrar", "token-falso"));
        // Mesmo com o token certo, a mesma conexão não tenta de novo.
        Assert.False(await tv.Conexao.InvokeAsync<bool>("Entrar", a.Token));

        var id = await MarcarAsync(a.Dono, a.Prof, "Ana Lima", $"{a.Hoje}T13:00");
        (await a.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
        (await a.Dono.PostAsync($"/api/consultas/{id}/chamar", null)).EnsureSuccessStatusCode();
        Assert.Null(await EsperarAsync(tv.Mudou, 800));
    }

    [Fact]
    public async Task PAINEL_REVOGADO_RECEBE_DESLIGADO_E_PARA_DE_RECEBER()
    {
        var a = await PreparaAsync("TvVivoRevoga");
        await using var tv = new TvOuvinte(api);
        await tv.Conexao.StartAsync();
        Assert.True(await tv.Conexao.InvokeAsync<bool>("Entrar", a.Token));

        (await a.Dono.DeleteAsync($"/api/paineis-tv/{a.PainelId}")).EnsureSuccessStatusCode();
        Assert.True(await EsperarAsync(tv.Desligado));

        var id = await MarcarAsync(a.Dono, a.Prof, "Rui Costa", $"{a.Hoje}T13:00");
        (await a.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
        (await a.Dono.PostAsync($"/api/consultas/{id}/chamar", null)).EnsureSuccessStatusCode();
        Assert.Null(await EsperarAsync(tv.Mudou, 800));

        // Revogado também não entra de novo, nem com conexão nova.
        await using var nova = new TvOuvinte(api);
        await nova.Conexao.StartAsync();
        Assert.False(await nova.Conexao.InvokeAsync<bool>("Entrar", a.Token));
    }
}
