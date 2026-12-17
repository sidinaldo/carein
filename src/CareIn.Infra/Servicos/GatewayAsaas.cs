using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareIn.Core.Planos;
using CareIn.Core.Servicos;
using Microsoft.Extensions.Logging;

namespace CareIn.Infra.Servicos;

/// <summary>===================== O ADAPTADOR DO ASAAS =====================
///
/// Gateway escolhido pelo Sidinaldo (2026-12-17), atrás de `IGatewayCobranca` (decisão do Muse).
/// Quando o dono assina o plano pago:
///   1. `POST customers` (nome + CPF/CNPJ, notificações LIGADAS: a régua de cobrança do Asaas avisa
///      vencimento e atraso) na primeira vez — o id `cus_…` fica na assinatura da clínica;
///   2. `POST subscriptions` mensal com `billingType: UNDEFINED` (Pix, boleto ou cartão, à escolha do
///      dono na página do Asaas), o valor do SERVIDOR em reais e a nossa referência;
///   3. `GET subscriptions/{id}/payments` para já mostrar o link da primeira mensalidade.
/// As mensalidades seguintes chegam pelo webhook (PAYMENT_CREATED / CONFIRMED / RECEIVED).
///
/// A chave da API vai no cabeçalho `access_token` e nunca em log. Sem redirecionamento automático.
/// Erro do Asaas vira recusa genérica (o corpo da resposta vai só ao log). NFS-e: configurada no
/// Asaas quando o plano pago ligar (precisa dos dados municipais da SoftIO).
/// ==============================================================================</summary>
public sealed class GatewayAsaas(HttpClient http, ILogger<GatewayAsaas> log) : IGatewayCobranca
{
    public const string Falhou = "O Asaas não aceitou o pedido agora. Tente de novo em alguns minutos.";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private sealed record ClienteAsaas(string Name, string CpfCnpj, string? Email, string ExternalReference, bool NotificationDisabled);
    private sealed record AssinaturaAsaas(string Customer, string BillingType, decimal Value, string NextDueDate, string Cycle,
        string Description, string ExternalReference);
    private sealed record Criado(string? Id);
    public sealed record PagamentoAsaas(string? Id, decimal? Value, string? DueDate, string? InvoiceUrl, string? Subscription, string? Status);
    private sealed record Lista(List<PagamentoAsaas>? Data);

    public async Task<AssinaturaNoGateway> AssinarAsync(ClienteDeCobranca cliente, string referencia, int valorCentavos,
        string descricao, DateOnly primeiroVencimento, CancellationToken ct, bool anual = false)
    {
        var idCliente = cliente.IdNoGateway;
        if (string.IsNullOrEmpty(idCliente))
        {
            var c = await EnviarAsync<Criado>(HttpMethod.Post, "customers",
                new ClienteAsaas(cliente.Nome, cliente.Documento, cliente.Email, $"clinica-{cliente.ClinicaId}", false), ct);
            idCliente = c?.Id ?? throw Recusa("cliente sem id");
        }

        var a = await EnviarAsync<Criado>(HttpMethod.Post, "subscriptions", new AssinaturaAsaas(idCliente, "UNDEFINED",
            valorCentavos / 100m, primeiroVencimento.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), anual ? "YEARLY" : "MONTHLY",
            descricao, referencia), ct);
        var idAssinatura = a?.Id ?? throw Recusa("assinatura sem id");

        // A primeira mensalidade, se o Asaas já gerou (senão, chega pelo webhook PAYMENT_CREATED).
        MensalidadeNoGateway? primeira = null;
        try
        {
            var lista = await EnviarAsync<Lista>(HttpMethod.Get, $"subscriptions/{Uri.EscapeDataString(idAssinatura)}/payments", null, ct);
            if (lista?.Data?.OrderBy(p => p.DueDate).FirstOrDefault() is { } p) primeira = Mensalidade(p);
        }
        catch (RegraDeNegocioException) { /* a assinatura existe; o link vem pelo webhook */ }

        return new AssinaturaNoGateway(idAssinatura, idCliente, primeira);
    }

    private sealed record NovoValor(decimal Value, bool UpdatePendingPayments);
    private sealed record Avulso(string Customer, string BillingType, decimal Value, string DueDate, string Description, string ExternalReference);
    private sealed record Estorno(decimal Value);

    /// <summary>`POST payments` (Pix, boleto ou cartão, à escolha na página do Asaas).</summary>
    public async Task<MensalidadeNoGateway> CobrarAvulsoAsync(string idCliente, string referencia, int valorCentavos,
        string descricao, DateOnly vencimento, CancellationToken ct)
    {
        var p = await EnviarAsync<PagamentoAsaas>(HttpMethod.Post, "payments", new Avulso(idCliente, "UNDEFINED", valorCentavos / 100m,
            vencimento.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), descricao, referencia), ct);
        return (p is null ? null : Mensalidade(p)) ?? throw Recusa("cobrança avulsa sem id");
    }

    private sealed record Fim(string EndDate);
    private sealed record ValorPagamento(decimal Value);

    /// <summary>`POST subscriptions/{id}` com `endDate`: nada é gerado depois desse dia.</summary>
    public async Task DefinirFimAsync(string idAssinatura, DateOnly ultimoDia, CancellationToken ct) =>
        await EnviarAsync<Criado>(HttpMethod.Post, $"subscriptions/{Uri.EscapeDataString(idAssinatura)}",
            new Fim(ultimoDia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ct);

    /// <summary>`POST payments/{id}` com o valor novo (só cobrança em aberto).</summary>
    public async Task AlterarValorPagamentoAsync(string idPagamento, int valorCentavos, CancellationToken ct) =>
        await EnviarAsync<Criado>(HttpMethod.Post, $"payments/{Uri.EscapeDataString(idPagamento)}", new ValorPagamento(valorCentavos / 100m), ct);

    /// <summary>`POST payments/{id}/refund` com o valor a devolver.</summary>
    public async Task EstornarAsync(string idPagamento, int valorCentavos, CancellationToken ct) =>
        await EnviarAsync<Criado>(HttpMethod.Post, $"payments/{Uri.EscapeDataString(idPagamento)}/refund",
            new Estorno(valorCentavos / 100m), ct);

    /// <summary>`POST subscriptions/{id}` com o valor novo, atualizando as mensalidades em aberto.</summary>
    public async Task AlterarValorAsync(string idAssinatura, int valorCentavos, CancellationToken ct) =>
        await EnviarAsync<Criado>(HttpMethod.Post, $"subscriptions/{Uri.EscapeDataString(idAssinatura)}",
            new NovoValor(valorCentavos / 100m, true), ct);

    /// <summary>`DELETE payments/{id}` (só cobrança em aberto).</summary>
    public async Task RemoverPagamentoAsync(string idPagamento, CancellationToken ct) =>
        await EnviarAsync<Criado>(HttpMethod.Delete, $"payments/{Uri.EscapeDataString(idPagamento)}", null, ct);

    public async Task CancelarAssinaturaAsync(string idAssinatura, CancellationToken ct) =>
        await EnviarAsync<Criado>(HttpMethod.Delete, $"subscriptions/{Uri.EscapeDataString(idAssinatura)}", null, ct);

    /// <summary>A mensalidade do Asaas no contrato do CareIn. Link só https.</summary>
    public static MensalidadeNoGateway? Mensalidade(PagamentoAsaas p)
    {
        if (string.IsNullOrEmpty(p.Id) || p.Value is null) return null;
        DateOnly.TryParseExact(p.DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var vence);
        var url = Uri.TryCreate(p.InvoiceUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? p.InvoiceUrl : null;
        return new MensalidadeNoGateway(p.Id, Centavos(p.Value.Value), vence, url);
    }

    internal static int Centavos(decimal reais) => (int)Math.Round(reais * 100m, MidpointRounding.AwayFromZero);

    private async Task<T?> EnviarAsync<T>(HttpMethod metodo, string rota, object? corpo, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(metodo, rota);
        if (corpo is not null) pedido.Content = JsonContent.Create(corpo, corpo.GetType(), options: Json);
        using var resp = await http.SendAsync(pedido, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var texto = await resp.Content.ReadAsStringAsync(ct);
            log.LogWarning("Asaas recusou {Metodo} {Rota}: {Status} {Corpo}", metodo, rota.Split('/')[0], (int)resp.StatusCode,
                texto.Length > 500 ? texto[..500] : texto);
            throw new RegraDeNegocioException(Falhou, conflito: true);
        }
        return await resp.Content.ReadFromJsonAsync<T>(Json, ct);
    }

    private RegraDeNegocioException Recusa(string motivo)
    {
        log.LogWarning("Resposta do Asaas inesperada: {Motivo}", motivo);
        return new RegraDeNegocioException(Falhou, conflito: true);
    }
}

/// <summary>O corpo do webhook do Asaas (`{ id, event, payment: {…} }`) no contrato do CareIn. Nulo =
/// não é aviso de mensalidade (outro recurso, corpo malformado).</summary>
public static class WebhookAsaas
{
    private sealed record Evento(string? Id, string? Event, GatewayAsaas.PagamentoAsaas? Payment);

    public static AvisoDePagamento? Traduzir(ReadOnlySpan<byte> corpo)
    {
        Evento? e;
        try { e = JsonSerializer.Deserialize<Evento>(corpo, GatewayAsaas.Json); }
        catch (JsonException) { return null; }
        var p = e?.Payment;
        if (e?.Event is null || p is null || GatewayAsaas.Mensalidade(p) is not { } m) return null;
        var evento = e.Event switch
        {
            "PAYMENT_CREATED" => EventoDePagamento.Criado,
            "PAYMENT_CONFIRMED" or "PAYMENT_RECEIVED" => EventoDePagamento.Pago,
            _ => EventoDePagamento.Outro
        };
        return new AvisoDePagamento(evento, m.IdNoGateway, p.Subscription, m.ValorCentavos,
            m.Vencimento == default ? null : m.Vencimento, m.UrlPagamento);
    }
}
