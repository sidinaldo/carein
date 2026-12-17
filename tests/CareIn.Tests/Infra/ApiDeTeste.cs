using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CareIn.Tests.Infra;

/// <summary>===================== A API DE VERDADE, DENTRO DO TESTE =====================
///
/// Sobe a API inteira em memória (TestServer: sem porta) contra o banco de teste. É aqui que um
/// 401 vira 200 sem ninguém perceber — autenticação, autorização, rate limit e filtro de erro só
/// existem no pipeline HTTP, e um teste de serviço não passa por eles.
///
/// Segredos sorteados por processo; ambiente "Teste" (user-secrets só carregam em Development).
/// ======================================================================================</summary>
public class ApiDeTeste : WebApplicationFactory<Program>
{
    public const string ChaveAdmin = "chave-de-administracao-de-teste-0123456789";
    public const string SegredoEvolution = "segredo-do-webhook-da-evolution-de-teste";
    public static readonly string ChaveJwt = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static readonly string PastaMidia =
        Path.Combine(Path.GetTempPath(), "carein-testes-midia-" + Environment.ProcessId);

    public static readonly string PastaProntuario =
        Path.Combine(Path.GetTempPath(), "carein-testes-prontuario-" + Environment.ProcessId);
    public const string SegredoCobranca = "segredo-do-webhook-de-cobranca-de-teste-0123456789";
    public static readonly string ChaveMestraProntuario = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private readonly Dictionary<string, string?> extras;

    public ApiDeTeste() : this(null) { }

    protected ApiDeTeste(Dictionary<string, string?>? extras)
    {
        BancoTeste.Garantir();
        this.extras = extras ?? [];
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Teste");
        var config = new Dictionary<string, string?>
        {
            ["ConnectionStrings:CareIn"] = BancoTeste.StringDeConexao,
            ["Jwt:Chave"] = ChaveJwt,
            ["Segredos:ChaveCifra"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Cadastro:ChaveAdministracao"] = ChaveAdmin,
            // O limite de verdade tem a sua classe (`RateLimitHttpTests`); aqui ele atrapalharia.
            ["RateLimit:GeralPorMinuto"] = "1000000",
            ["RateLimit:LoginPorMinuto"] = "1000000",
            ["RateLimit:ConvitePorMinuto"] = "1000000",
            ["RateLimit:CadastroPorHora"] = "1000000",
            ["RateLimit:AdminPorHora"] = "1000000",
            ["RateLimit:AdminLeituraPorHora"] = "1000000",
            ["RateLimit:PortalPorMinuto"] = "1000000",
            ["RateLimit:PortalMarcarPorHora"] = "1000000",
            ["RateLimit:WebhookPorMinuto"] = "1000000",
            ["Evolution:SegredoWebhook"] = SegredoEvolution,
            // A rodada de mídia é chamada à mão nos testes; o disco é uma pasta temporária do processo.
            ["Midia:BaixadorLigado"] = "false",
            ["Lembretes:RodadaLigada"] = "false",
            ["Midia:Pasta"] = PastaMidia,
            ["Prontuario:Pasta"] = PastaProntuario,
            ["Prontuario:ChaveMestra"] = ChaveMestraProntuario,
            // Cobrança LIGADA no teste, com um gateway falso (ver `GatewayDeTeste`).
            ["Cobranca:Ligada"] = "true",
            ["Cobranca:SegredoWebhook"] = SegredoCobranca,
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Microsoft"] = "Critical",
        };
        foreach (var (k, v) in extras) config[k] = v;
        // `UseSetting`: o Program lê a configuração ANTES do Build.
        foreach (var (k, v) in config) builder.UseSetting(k, v);
        builder.ConfigureTestServices(s =>
        {
            s.RemoveAll<CareIn.Core.Planos.IGatewayCobranca>();
            s.AddSingleton<CareIn.Core.Planos.IGatewayCobranca, GatewayDeTeste>();
        });
    }

    public async Task<HttpResponseMessage> LoginAsync(string email, string senha) =>
        await CreateClient().PostAsJsonAsync("/api/auth/login", new { email, senha });

    public async Task<string> TokenAsync(string email, string senha = Semente.SenhaPadrao)
    {
        var resp = await LoginAsync(email, senha);
        resp.EnsureSuccessStatusCode();
        var corpo = await resp.Content.ReadFromJsonAsync<RespostaTokenTeste>();
        return corpo!.Token;
    }

    public HttpClient ComToken(string token)
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    public async Task<HttpClient> ComoAsync(string email) => ComToken(await TokenAsync(email));
}

public sealed record UsuarioTeste(long Id, string Nome, string Email, string Papel);
public sealed record RespostaTokenTeste(string Token, DateTime ExpiraEm, UsuarioTeste Usuario);
public sealed record MembroTeste(long Id, string Nome, string Email, string Papel, bool Ativo);
public sealed record EventoTeste(long Id, long? UsuarioId, string Acao, string? Alvo);

/// <summary>O gateway de mentira: devolve um link previsível, sem rede.</summary>
public sealed class GatewayDeTeste : CareIn.Core.Planos.IGatewayCobranca
{
    public Task<CareIn.Core.Planos.CobrancaNoGateway> CriarAsync(string referencia, int valorCentavos, string descricao, CancellationToken ct) =>
        Task.FromResult(new CareIn.Core.Planos.CobrancaNoGateway("gw-" + referencia, "https://pagamento.exemplo/" + referencia));
}
