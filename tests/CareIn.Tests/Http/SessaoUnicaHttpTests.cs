using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Tests.Infra;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== UM LOGIN, UMA SESSÃO =====================
///
/// A entra, B entra com o mesmo login: A cai na hora (API e canal ao vivo) sabendo por quê, B
/// continua. Sair e trocar a senha encerram no servidor. E a clínica vê cada acesso.
/// ======================================================================</summary>
[Collection("banco")]
public sealed class SessaoUnicaHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private const string Chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
    private const string Iphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1";

    private sealed record Acesso(string Id, long UsuarioId, string Pessoa, DateTime Quando, string? Navegador, string? Ip,
        string Situacao, string Texto, DateTime? FimEm, bool EstaSessao);
    private sealed record Historico(List<Acesso> Acessos, bool TemMais);

    private async Task<string> EntrarAsync(string email, string agente = Chrome, string senha = Semente.SenhaPadrao)
    {
        var c = api.CreateClient();
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", agente);
        var r = await c.PostAsJsonAsync("/api/auth/login", new { email, senha });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<RespostaTokenTeste>())!.Token;
    }

    private static async Task<(HttpStatusCode Status, string? Motivo, string Corpo)> LerAsync(HttpClient c, string rota = "/api/pacientes")
    {
        var r = await c.GetAsync(rota);
        var corpo = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, r.StatusCode == HttpStatusCode.Unauthorized
            ? JsonDocument.Parse(corpo).RootElement.GetProperty("motivo").GetString() : null, corpo);
    }

    private HubConnection Hub(string token) => new HubConnectionBuilder()
        .WithUrl(new Uri(api.Server.BaseAddress, "/hub/clinica"), o =>
        {
            o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
            o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();

    [Fact]
    public async Task B_ENTRA_E_A_E_RECUSADO_NA_HORA_COM_O_MOTIVO_E_SEM_DADO()
    {
        var c = await Semente.ClinicaAsync("Unica");
        var a = api.ComToken(await EntrarAsync(c.Recepcionista.Email));
        var outraPessoa = api.ComToken(await EntrarAsync(c.Dono.Email));
        Assert.Equal(HttpStatusCode.OK, (await LerAsync(a)).Status); // e a conferência fica na memória de 30 s

        var b = api.ComToken(await EntrarAsync(c.Recepcionista.Email, Iphone));

        foreach (var rota in new[] { "/api/pacientes", "/api/auth/eu", "/api/menu/contadores", "/api/legal/pendencias" })
        {
            var (status, motivo, corpo) = await LerAsync(a, rota);
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            Assert.Equal("outro_login", motivo);
            Assert.Contains("entrou em outro lugar", corpo);
            Assert.DoesNotContain("Clinica Unica", corpo);
        }
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await a.PostAsJsonAsync("/api/pacientes", new { nome = "Não entra", telefone = "84988880000" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LerAsync(b)).Status);
        Assert.Equal(HttpStatusCode.OK, (await LerAsync(outraPessoa)).Status); // só cai o mesmo login
    }

    [Fact]
    public async Task A_CONEXAO_AO_VIVO_DE_A_E_CORTADA_NAO_RECONECTA_E_A_DE_B_SEGUE()
    {
        var c = await Semente.ClinicaAsync("UnicaHub");
        var tokenA = await EntrarAsync(c.Recepcionista.Email);
        await using var hubA = Hub(tokenA);
        var caiu = new TaskCompletionSource();
        hubA.Closed += _ => { caiu.TrySetResult(); return Task.CompletedTask; };
        await hubA.StartAsync();

        var tokenB = await EntrarAsync(c.Recepcionista.Email);
        await using var hubB = Hub(tokenB);
        var avisoB = new TaskCompletionSource();
        hubB.On("conversas", () => avisoB.TrySetResult());
        await hubB.StartAsync();

        await caiu.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await using var deNovo = Hub(tokenA);
        var erro = await Assert.ThrowsAsync<HttpRequestException>(() => deNovo.StartAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, erro.StatusCode);

        await ((CareIn.Core.IAvisosAoVivo)api.Services.GetService(typeof(CareIn.Core.IAvisosAoVivo))!).ConversasMudaramAsync(c.Id);
        await avisoB.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HubConnectionState.Connected, hubB.State);
    }

    [Fact]
    public async Task SAIR_ENCERRA_NO_SERVIDOR_E_UM_SAIR_ATRASADO_NAO_DERRUBA_QUEM_ENTROU_DEPOIS()
    {
        var c = await Semente.ClinicaAsync("UnicaSair");
        var a = api.ComToken(await EntrarAsync(c.Dono.Email));
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync("/api/auth/sair", null)).StatusCode);
        Assert.Equal((HttpStatusCode.Unauthorized, "saiu"), (await LerAsync(a)) is var x ? (x.Status, x.Motivo) : default);

        a = api.ComToken(await EntrarAsync(c.Dono.Email));
        var b = api.ComToken(await EntrarAsync(c.Dono.Email));
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.PostAsync("/api/auth/sair", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LerAsync(b)).Status);
    }

    [Fact]
    public async Task TROCAR_A_SENHA_ENCERRA_A_SESSAO_E_SO_A_NOVA_ENTRA()
    {
        var c = await Semente.ClinicaAsync("UnicaSenha");
        var medico = api.ComToken(await EntrarAsync(c.Medico.Email));
        const string nova = "outra-senha-456";

        var errada = await medico.PostAsJsonAsync("/api/auth/senha", new { senhaAtual = "nao-e-esta-123", novaSenha = nova });
        Assert.Equal(HttpStatusCode.BadRequest, errada.StatusCode);
        var curta = await medico.PostAsJsonAsync("/api/auth/senha", new { senhaAtual = Semente.SenhaPadrao, novaSenha = "curta" });
        Assert.Equal(HttpStatusCode.BadRequest, curta.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LerAsync(medico)).Status); // recusa não derruba

        Assert.Equal(HttpStatusCode.NoContent,
            (await medico.PostAsJsonAsync("/api/auth/senha", new { senhaAtual = Semente.SenhaPadrao, novaSenha = nova })).StatusCode);
        Assert.Equal("senha_trocada", (await LerAsync(medico)).Motivo);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(c.Medico.Email, Semente.SenhaPadrao)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.LoginAsync(c.Medico.Email, nova)).StatusCode);
    }

    [Fact]
    public async Task LOGINS_NO_MESMO_INSTANTE_DEIXAM_UMA_SESSAO_SO()
    {
        var c = await Semente.ClinicaAsync("UnicaCorrida");
        var tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => EntrarAsync(c.Dono.Email)));
        var respostas = await Task.WhenAll(tokens.Select(t => LerAsync(api.ComToken(t))));
        Assert.Equal(1, respostas.Count(r => r.Status == HttpStatusCode.OK));

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        Assert.Equal(8, await db.Sessoes.CountAsync());
        Assert.Equal(1, await db.Sessoes.CountAsync(s => s.EncerradaEm == null));
    }

    [Fact]
    public async Task ENTRAR_COM_A_OUTRA_SESSAO_EM_USO_NUNCA_RECUSA_A_NOVA_NEM_RESSUSCITA_A_VELHA()
    {
        // A martela a API enquanto B entra: a memória de 30 s não pode guardar o estado de antes.
        var c = await Semente.ClinicaAsync("UnicaMemoria");
        for (var rodada = 0; rodada < 15; rodada++)
        {
            var a = api.ComToken(await EntrarAsync(c.Dono.Email));
            using var parar = new CancellationTokenSource();
            var uso = Task.WhenAll(Enumerable.Range(0, 4).Select(async _ => { while (!parar.IsCancellationRequested) await a.GetAsync("/api/auth/eu"); }));
            var b = api.ComToken(await EntrarAsync(c.Dono.Email));
            Assert.Equal(HttpStatusCode.OK, (await LerAsync(b, "/api/auth/eu")).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await LerAsync(a, "/api/auth/eu")).Status);
            parar.Cancel();
            await uso;
        }
    }

    [Fact]
    public async Task O_TOKEN_DE_ANTES_DO_HISTORICO_TAMBEM_SABE_QUE_FOI_OUTRO_LOGIN()
    {
        // Quem já estava logado quando esta versão subiu não tem linha em sessoes_acesso.
        var c = await Semente.ClinicaAsync("UnicaAntiga");
        var a = api.ComToken(await EntrarAsync(c.Dono.Email));
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
            await db.Sessoes.ExecuteDeleteAsync();
        await EntrarAsync(c.Dono.Email);
        Assert.Equal("outro_login", (await LerAsync(a)).Motivo);
    }

    [Fact]
    public async Task O_HISTORICO_MOSTRA_HORA_IP_E_NAVEGADOR_SO_PARA_QUEM_PODE_E_SO_DA_CLINICA()
    {
        var c = await Semente.ClinicaAsync("UnicaHist");
        var outra = await Semente.ClinicaAsync("UnicaOutra");
        await EntrarAsync(outra.Dono.Email);
        await EntrarAsync(c.Recepcionista.Email, Chrome);
        await api.LoginAsync(c.Recepcionista.Email, "senha-errada-123");
        var recepcao = api.ComToken(await EntrarAsync(c.Recepcionista.Email, Iphone));
        var dono = api.ComToken(await EntrarAsync(c.Dono.Email));

        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/acessos")).StatusCode);

        var h = (await dono.GetFromJsonAsync<Historico>("/api/acessos"))!;
        Assert.Equal([
            (c.Dono.Id, "aberta", "Chrome no Windows", true),
            (c.Recepcionista.Id, "aberta", "Safari no iPhone", false),
            (c.Recepcionista.Id, "senha_errada", null, false),
            (c.Recepcionista.Id, "outro_login", "Chrome no Windows", false)
        ], h.Acessos.Select(x => (x.UsuarioId, x.Situacao, x.Navegador, x.EstaSessao)));
        Assert.All(h.Acessos, x => { Assert.False(string.IsNullOrEmpty(x.Ip)); Assert.InRange(x.Quando, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(1)); });
        Assert.NotNull(h.Acessos[3].FimEm);

        var so = (await dono.GetFromJsonAsync<Historico>($"/api/acessos?usuarioId={c.Dono.Id}"))!;
        Assert.Single(so.Acessos);
        // Id de outra clínica: nada, nem nome.
        Assert.Empty((await dono.GetFromJsonAsync<Historico>($"/api/acessos?usuarioId={outra.Dono.Id}"))!.Acessos);
    }

    [Fact]
    public async Task A_TV_NAO_DEPENDE_DO_LOGIN_DE_NINGUEM()
    {
        var c = await Semente.ClinicaAsync("UnicaTv");
        var dono = api.ComToken(await EntrarAsync(c.Dono.Email));
        var criado = await (await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "Sala" })).Content.ReadFromJsonAsync<JsonElement>();
        var token = criado.GetProperty("token").GetString();
        await using var tv = new HubConnectionBuilder().WithUrl(new Uri(api.Server.BaseAddress, "/hub/tv"), o =>
        {
            o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            o.Transports = HttpTransportType.LongPolling;
        }).Build();
        var avisou = new TaskCompletionSource();
        tv.On("tv", () => avisou.TrySetResult());
        await tv.StartAsync();
        Assert.True(await tv.InvokeAsync<bool>("Entrar", token));

        await EntrarAsync(c.Dono.Email);                                    // derruba quem criou o painel
        Assert.Equal(HttpStatusCode.Unauthorized, (await LerAsync(dono)).Status);

        await ((CareIn.Core.IAvisosAoVivo)api.Services.GetService(typeof(CareIn.Core.IAvisosAoVivo))!).TvMudouAsync(c.Id);
        await avisou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HubConnectionState.Connected, tv.State);
    }

    [Theory]
    [InlineData(Chrome, "Chrome no Windows")]
    [InlineData(Iphone, "Safari no iPhone")]
    [InlineData(Chrome + " Edg/140.0.0.0", "Edge no Windows")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0", "Firefox no Linux")]
    [InlineData("Mozilla/5.0 (Linux; Android 15) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Mobile Safari/537.36", "Chrome no Android")]
    [InlineData("curl/8.0", null)]
    [InlineData("", null)]
    public void O_NAVEGADOR_VIRA_TEXTO_DE_GENTE(string agente, string? esperado) => Assert.Equal(esperado, NomeDoNavegador.De(agente));

    [Fact]
    public async Task TOKEN_INVENTADO_RECEBE_A_RECUSA_SEM_MOTIVO()
    {
        var (status, motivo, _) = await LerAsync(api.ComToken("isto.nao.vale"));
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Null(motivo);
    }
}
