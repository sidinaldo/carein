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
            ["Asaas:ChaveApi"] = "chave-falsa-de-teste-nunca-sai-daqui",
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Microsoft"] = "Critical",
        };
        foreach (var (k, v) in extras) config[k] = v;
        // `UseSetting`: o Program lê a configuração ANTES do Build.
        foreach (var (k, v) in config) builder.UseSetting(k, v);
        builder.ConfigureTestServices(s =>
        {
            s.RemoveAll<CareIn.Core.Planos.IGatewayCobranca>();
            s.AddSingleton<GatewayDeTeste>();
            s.AddSingleton<CareIn.Core.Planos.IGatewayCobranca>(sp => sp.GetRequiredService<GatewayDeTeste>());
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

/// <summary>O gateway de mentira: guarda o que pediram e devolve ids previsíveis, sem rede.</summary>
public sealed class GatewayDeTeste : CareIn.Core.Planos.IGatewayCobranca
{
    public readonly System.Collections.Concurrent.ConcurrentBag<(long ClinicaId, int Valor, string Documento)> Assinaturas = [];
    public readonly System.Collections.Concurrent.ConcurrentBag<string> Canceladas = [];

    public Task<CareIn.Core.Planos.AssinaturaNoGateway> AssinarAsync(CareIn.Core.Planos.ClienteDeCobranca cliente, string referencia,
        int valorCentavos, string descricao, DateOnly primeiroVencimento, CancellationToken ct, bool anual = false)
    {
        Assinaturas.Add((cliente.ClinicaId, valorCentavos, cliente.Documento));
        if (anual) Anuais.Add(cliente.ClinicaId);
        var id = $"sub_{cliente.ClinicaId}_{Guid.NewGuid():N}";
        return Task.FromResult(new CareIn.Core.Planos.AssinaturaNoGateway(id, cliente.IdNoGateway ?? $"cus_{cliente.ClinicaId}",
            new CareIn.Core.Planos.MensalidadeNoGateway($"pay_{id}_1", valorCentavos, primeiroVencimento, $"https://sandbox.asaas.com/i/{id}")));
    }

    public Task CancelarAssinaturaAsync(string idAssinatura, CancellationToken ct) { Canceladas.Add(idAssinatura); return Task.CompletedTask; }

    public readonly System.Collections.Concurrent.ConcurrentQueue<(string IdAssinatura, int Valor)> ValoresAlterados = new();
    public Task AlterarValorAsync(string idAssinatura, int valorCentavos, CancellationToken ct)
    { ValoresAlterados.Enqueue((idAssinatura, valorCentavos)); return Task.CompletedTask; }

    public readonly System.Collections.Concurrent.ConcurrentBag<long> Anuais = [];
    public readonly System.Collections.Concurrent.ConcurrentQueue<(string IdCliente, int Valor, string Descricao, string IdPagamento)> Avulsas = new();
    public Task<CareIn.Core.Planos.MensalidadeNoGateway> CobrarAvulsoAsync(string idCliente, string referencia, int valorCentavos,
        string descricao, DateOnly vencimento, CancellationToken ct)
    {
        var id = $"pay_avulso_{Guid.NewGuid():N}";
        Avulsas.Enqueue((idCliente, valorCentavos, descricao, id));
        return Task.FromResult(new CareIn.Core.Planos.MensalidadeNoGateway(id, valorCentavos, vencimento, $"https://sandbox.asaas.com/i/{id}"));
    }

    public readonly System.Collections.Concurrent.ConcurrentQueue<(string IdPagamento, int Valor)> Estornos = new();
    public Task EstornarAsync(string idPagamento, int valorCentavos, CancellationToken ct)
    { Estornos.Enqueue((idPagamento, valorCentavos)); return Task.CompletedTask; }

    public readonly System.Collections.Concurrent.ConcurrentQueue<(string IdAssinatura, DateOnly Fim)> Fins = new();
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> PagamentosRemovidos = new();
    public Task RemoverPagamentoAsync(string idPagamento, CancellationToken ct) { PagamentosRemovidos.Enqueue(idPagamento); return Task.CompletedTask; }

    public Task DefinirFimAsync(string idAssinatura, DateOnly ultimoDia, CancellationToken ct)
    { Fins.Enqueue((idAssinatura, ultimoDia)); return Task.CompletedTask; }

    public readonly System.Collections.Concurrent.ConcurrentQueue<(string IdPagamento, int Valor)> ValoresDePagamento = new();
    public Task AlterarValorPagamentoAsync(string idPagamento, int valorCentavos, CancellationToken ct)
    { ValoresDePagamento.Enqueue((idPagamento, valorCentavos)); return Task.CompletedTask; }
}
