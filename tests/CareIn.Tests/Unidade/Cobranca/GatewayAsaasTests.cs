using System.Net;
using System.Text;
using System.Text.Json;
using CareIn.Core.Planos;
using CareIn.Core.Servicos;
using CareIn.Infra.Servicos;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Unidade.Cobranca;

/// <summary>O adaptador do Asaas contra um Asaas falso: forma dos pedidos, valor em reais, cobrança
/// UNDEFINED/MONTHLY, link só https, e erro do Asaas vira recusa genérica.</summary>
public class GatewayAsaasTests
{
    private sealed class AsaasFalso : HttpMessageHandler
    {
        public readonly List<(HttpMethod Metodo, string Caminho, string? Chave, JsonElement? Corpo)> Pedidos = [];
        public HttpStatusCode StatusAssinatura = HttpStatusCode.OK;
        public string UrlFatura = "https://sandbox.asaas.com/i/pay_1";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            JsonElement? corpo = r.Content is null ? null : JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement.Clone();
            Pedidos.Add((r.Method, r.RequestUri!.AbsolutePath, r.Headers.TryGetValues("access_token", out var v) ? v.Single() : null, corpo));
            var caminho = r.RequestUri.AbsolutePath;
            string json = caminho switch
            {
                "/v3/customers" => """{"id":"cus_1"}""",
                "/v3/subscriptions" when StatusAssinatura != HttpStatusCode.OK => """{"errors":[{"description":"cpfCnpj inválido"}]}""",
                "/v3/subscriptions" => """{"id":"sub_1"}""",
                "/v3/payments" => """{"id":"pay_9","value":348.0,"dueDate":"2027-02-01","invoiceUrl":"https://sandbox.asaas.com/i/pay_9"}""",
                "/v3/subscriptions/sub_1/payments" =>
                    "{\"data\":[{\"id\":\"pay_1\",\"value\":199.9,\"dueDate\":\"2027-01-05\",\"invoiceUrl\":\"" + UrlFatura + "\",\"subscription\":\"sub_1\"}]}",
                _ => """{"deleted":true,"id":"sub_1"}"""
            };
            var status = caminho == "/v3/subscriptions" && r.Method == HttpMethod.Post ? StatusAssinatura : HttpStatusCode.OK;
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static (GatewayAsaas, AsaasFalso) Novo()
    {
        var falso = new AsaasFalso();
        var http = new HttpClient(falso) { BaseAddress = new Uri(OpcoesAsaas.Sandbox) };
        http.DefaultRequestHeaders.Add("access_token", "chave-falsa");
        return (new GatewayAsaas(http, NullLogger<GatewayAsaas>.Instance), falso);
    }

    private static readonly ClienteDeCobranca Cliente = new(7, "Clínica Sol", "11222333000181", "dono@sol.local", null);

    [Fact]
    public async Task ASSINA_MENSAL_SEM_FORMA_FIXA_COM_O_VALOR_EM_REAIS_E_A_CHAVE_NO_CABECALHO()
    {
        var (g, falso) = Novo();
        var r = await g.AssinarAsync(Cliente, "clinica-7-abc", 19990, "CareIn · plano Essencial", new DateOnly(2027, 1, 5), default);

        Assert.Equal(("sub_1", "cus_1"), (r.IdAssinatura, r.IdCliente));
        Assert.Equal(new MensalidadeNoGateway("pay_1", 19990, new DateOnly(2027, 1, 5), "https://sandbox.asaas.com/i/pay_1"), r.Primeira);
        Assert.All(falso.Pedidos, p => Assert.Equal("chave-falsa", p.Chave));
        Assert.Equal(["/v3/customers", "/v3/subscriptions", "/v3/subscriptions/sub_1/payments"], falso.Pedidos.Select(p => p.Caminho));

        var cli = falso.Pedidos[0].Corpo!.Value;
        Assert.Equal("11222333000181", cli.GetProperty("cpfCnpj").GetString());
        Assert.False(cli.GetProperty("notificationDisabled").GetBoolean()); // régua de cobrança do Asaas ligada
        var sub = falso.Pedidos[1].Corpo!.Value;
        Assert.Equal("cus_1", sub.GetProperty("customer").GetString());
        Assert.Equal("UNDEFINED", sub.GetProperty("billingType").GetString());
        Assert.Equal("MONTHLY", sub.GetProperty("cycle").GetString());
        Assert.Equal(199.90m, sub.GetProperty("value").GetDecimal());
        Assert.Equal("2027-01-05", sub.GetProperty("nextDueDate").GetString());
        Assert.Equal("clinica-7-abc", sub.GetProperty("externalReference").GetString());
    }

    [Fact]
    public async Task CLIENTE_JA_CRIADO_NAO_E_CRIADO_DE_NOVO_E_LINK_SEM_HTTPS_E_DESCARTADO()
    {
        var (g, falso) = Novo();
        falso.UrlFatura = "http://inseguro.example/i/pay_1";
        var r = await g.AssinarAsync(Cliente with { IdNoGateway = "cus_9" }, "ref", 15000, "d", new DateOnly(2027, 1, 5), default);
        Assert.DoesNotContain(falso.Pedidos, p => p.Caminho == "/v3/customers");
        Assert.Equal("cus_9", falso.Pedidos[0].Corpo!.Value.GetProperty("customer").GetString());
        Assert.Null(r.Primeira!.UrlPagamento);
    }

    [Fact]
    public async Task ERRO_DO_ASAAS_VIRA_RECUSA_GENERICA_E_CANCELAR_USA_DELETE()
    {
        var (g, falso) = Novo();
        falso.StatusAssinatura = HttpStatusCode.BadRequest;
        var e = await Assert.ThrowsAsync<RegraDeNegocioException>(() =>
            g.AssinarAsync(Cliente, "ref", 15000, "d", new DateOnly(2027, 1, 5), default));
        Assert.Equal(GatewayAsaas.Falhou, e.Message);

        await g.AlterarValorAsync("sub_1", 27800, default);
        var alt = falso.Pedidos[^1];
        Assert.Equal((HttpMethod.Post, "/v3/subscriptions/sub_1"), (alt.Metodo, alt.Caminho));
        Assert.Equal(278.00m, alt.Corpo!.Value.GetProperty("value").GetDecimal());
        Assert.True(alt.Corpo!.Value.GetProperty("updatePendingPayments").GetBoolean());

        await g.CancelarAssinaturaAsync("sub_1", default);
        Assert.Equal((HttpMethod.Delete, "/v3/subscriptions/sub_1"), (falso.Pedidos[^1].Metodo, falso.Pedidos[^1].Caminho));
    }

    [Theory]
    [InlineData("PAYMENT_CREATED", EventoDePagamento.Criado)]
    [InlineData("PAYMENT_CONFIRMED", EventoDePagamento.Pago)]
    [InlineData("PAYMENT_RECEIVED", EventoDePagamento.Pago)]
    [InlineData("PAYMENT_OVERDUE", EventoDePagamento.Outro)]
    public void WEBHOOK_TRADUZ_O_EVENTO_DO_ASAAS(string evento, EventoDePagamento esperado)
    {
        var corpo = "{\"id\":\"evt_1\",\"event\":\"" + evento + "\",\"payment\":{\"id\":\"pay_2\",\"subscription\":\"sub_1\",\"value\":199.00,\"netValue\":195.01,\"dueDate\":\"2027-02-05\",\"invoiceUrl\":\"https://sandbox.asaas.com/i/pay_2\"}}";
        var a = WebhookAsaas.Traduzir(Encoding.UTF8.GetBytes(corpo));
        Assert.Equal(new AvisoDePagamento(esperado, "pay_2", "sub_1", 19900, new DateOnly(2027, 2, 5), "https://sandbox.asaas.com/i/pay_2"), a);
    }

    [Theory]
    [InlineData("não é json")]
    [InlineData("{\"event\":\"PAYMENT_RECEIVED\"}")]
    [InlineData("{\"event\":\"SUBSCRIPTION_CREATED\",\"subscription\":{\"id\":\"sub_1\"}}")]
    public void WEBHOOK_SEM_MENSALIDADE_E_IGNORADO(string corpo) =>
        Assert.Null(WebhookAsaas.Traduzir(Encoding.UTF8.GetBytes(corpo)));

    [Fact]
    public async Task ANUAL_A_VISTA_E_YEARLY_AVULSA_E_ESTORNO_TEM_A_FORMA_DO_ASAAS()
    {
        var (g, falso) = Novo();
        await g.AssinarAsync(Cliente with { IdNoGateway = "cus_9" }, "ref", 254400, "d", new DateOnly(2027, 1, 5), default, anual: true);
        Assert.Equal("YEARLY", falso.Pedidos[0].Corpo!.Value.GetProperty("cycle").GetString());
        Assert.Equal(2544.00m, falso.Pedidos[0].Corpo!.Value.GetProperty("value").GetDecimal());

        var m = await g.CobrarAvulsoAsync("cus_9", "adicional-7-x", 34800, "adicional", new DateOnly(2027, 2, 1), default);
        Assert.Equal(new MensalidadeNoGateway("pay_9", 34800, new DateOnly(2027, 2, 1), "https://sandbox.asaas.com/i/pay_9"), m);
        var av = falso.Pedidos[^1];
        Assert.Equal((HttpMethod.Post, "/v3/payments"), (av.Metodo, av.Caminho));
        Assert.Equal(("cus_9", "UNDEFINED", 348.00m, "adicional-7-x"), (av.Corpo!.Value.GetProperty("customer").GetString(),
            av.Corpo!.Value.GetProperty("billingType").GetString(), av.Corpo!.Value.GetProperty("value").GetDecimal(),
            av.Corpo!.Value.GetProperty("externalReference").GetString()));

        await g.EstornarAsync("pay_9", 12345, default);
        var est = falso.Pedidos[^1];
        Assert.Equal((HttpMethod.Post, "/v3/payments/pay_9/refund", 123.45m), (est.Metodo, est.Caminho, est.Corpo!.Value.GetProperty("value").GetDecimal()));
    }

    [Fact]
    public async Task NAO_RENOVAR_DEFINE_O_FIM_E_CREDITO_MUDA_O_VALOR_DA_COBRANCA_EM_ABERTO()
    {
        var (g, falso) = Novo();
        await g.DefinirFimAsync("sub_1", new DateOnly(2027, 12, 31), default);
        var fim = falso.Pedidos[^1];
        Assert.Equal((HttpMethod.Post, "/v3/subscriptions/sub_1", "2027-12-31"),
            (fim.Metodo, fim.Caminho, fim.Corpo!.Value.GetProperty("endDate").GetString()));
        Assert.False(fim.Corpo!.Value.TryGetProperty("value", out _));

        await g.AlterarValorPagamentoAsync("pay_2", 226900, default);
        var pg = falso.Pedidos[^1];
        Assert.Equal((HttpMethod.Post, "/v3/payments/pay_2", 2269.00m), (pg.Metodo, pg.Caminho, pg.Corpo!.Value.GetProperty("value").GetDecimal()));
    }
}
