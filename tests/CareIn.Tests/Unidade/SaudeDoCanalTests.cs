using System.Net;
using CareIn.Infra;
using CareIn.Infra.Evolution;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CareIn.Tests.Unidade;

/// <summary>Bloco 6: a saúde do canal e o log sem dado do paciente.</summary>
public sealed class SaudeDoCanalTests
{
    private sealed class Resposta(Func<HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<string> Pedidos { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Pedidos.Add(req.RequestUri!.ToString());
            return Task.FromResult(responder());
        }
    }

    private sealed class Fabrica(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("http://carein-evolution:8080/") };
    }

    private static readonly OpcoesEvolution Configurada = new() { BaseUrl = "http://carein-evolution:8080", ApiKey = "k" };

    private static Task<HealthCheckResult> Checar(OpcoesEvolution o, Func<HttpResponseMessage> responder) =>
        new SaudeDaEvolution(new Fabrica(new Resposta(responder)), o).CheckHealthAsync(new HealthCheckContext());

    [Fact]
    public async Task EVOLUTION_RESPONDENDO_E_SAUDAVEL()
    {
        var r = await Checar(Configurada, () => new HttpResponseMessage(HttpStatusCode.OK));
        Assert.Equal(HealthStatus.Healthy, r.Status);
    }

    [Fact]
    public async Task EVOLUTION_COM_ERRO_DEGRADA_MAS_NAO_DERRUBA_A_API()
    {
        var r = await Checar(Configurada, () => new HttpResponseMessage(HttpStatusCode.BadGateway));
        Assert.Equal(HealthStatus.Degraded, r.Status);
    }

    [Fact]
    public async Task EVOLUTION_FORA_DO_AR_DEGRADA()
    {
        var r = await Checar(Configurada, () => throw new HttpRequestException("recusada"));
        Assert.Equal(HealthStatus.Degraded, r.Status);
    }

    [Fact]
    public async Task SEM_EVOLUTION_CONFIGURADA_NAO_HA_O_QUE_CHECAR()
    {
        var handler = new Resposta(() => throw new InvalidOperationException("não devia chamar"));
        var r = await new SaudeDaEvolution(new Fabrica(handler), new OpcoesEvolution { ApiKey = "" })
            .CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Healthy, r.Status);
        Assert.Empty(handler.Pedidos);
    }

    [Theory]
    [InlineData("""{"status":400,"response":{"message":[{"exists":false,"jid":"5584988887777@s.whatsapp.net","number":"5584988887777"}]}}""")]
    [InlineData("""{"error":"Bad Request","number":"558488887777"}""")]
    public void O_CORPO_DE_ERRO_DA_EVOLUTION_VAI_AO_LOG_SEM_O_NUMERO(string corpo)
    {
        var limpo = ClienteEvolution.CorpoParaLog(corpo);
        Assert.DoesNotContain("88887777", limpo);
        Assert.Contains("<numero>", limpo);
    }

    [Fact]
    public void O_CORPO_DE_ERRO_E_CORTADO()
    {
        Assert.True(ClienteEvolution.CorpoParaLog(new string('x', 5000)).Length <= 301);
        Assert.Equal("", ClienteEvolution.CorpoParaLog(null));
    }
}
