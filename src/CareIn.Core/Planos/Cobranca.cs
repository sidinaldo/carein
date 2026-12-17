using System.Security.Cryptography;
using System.Text;

namespace CareIn.Core.Planos;

/// <summary>`Cobranca:*`. DESLIGADA por padrão: sem `Ligada` e sem segredo, nenhuma cobrança nasce e o
/// webhook "não existe" (404). Liga-se só quando houver preço definido e gateway escolhido.</summary>
public sealed class OpcoesCobranca
{
    public bool Ligada { get; set; }

    /// <summary>Segredo do webhook do gateway (HMAC-SHA256 do corpo). Só em user-secrets/.env.</summary>
    public string? SegredoWebhook { get; set; }
}

/// <summary>A cobrança pedida ao gateway: onde o dono paga.</summary>
public sealed record CobrancaNoGateway(string IdNoGateway, string UrlPagamento);

/// <summary>A porta do gateway de pagamento (ports &amp; adapters). O gateway real (Asaas, Mercado Pago,
/// Stripe…) é decisão e credencial do Sidinaldo; até lá a implementação é `GatewayNaoConfigurado`.
///
/// ⚠️ O VALOR vem do servidor (`cobrancas.valor_centavos`, copiado do plano). Nada que o cliente
/// mande entra aqui.</summary>
public interface IGatewayCobranca
{
    Task<CobrancaNoGateway> CriarAsync(string referencia, int valorCentavos, string descricao, CancellationToken ct);
}

/// <summary>O aviso do gateway, já traduzido pelo adaptador para o contrato do CareIn.</summary>
public sealed record AvisoDePagamento(string Referencia, int ValorCentavos, string Situacao, string? IdNoGateway);

/// <summary>A assinatura do webhook: `sha256=&lt;hex&gt;` do HMAC-SHA256 dos BYTES crus do corpo com o
/// segredo. Comparação em tempo constante; segredo vazio nunca confere.</summary>
public static class AssinaturaWebhookCobranca
{
    public const string Cabecalho = "X-CareIn-Assinatura";

    public static string Calcular(byte[] corpo, string segredo) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(segredo), corpo));

    public static bool Confere(byte[] corpo, string? recebida, string? segredo)
    {
        if (string.IsNullOrEmpty(segredo) || string.IsNullOrEmpty(recebida)) return false;
        var esperada = Encoding.ASCII.GetBytes(Calcular(corpo, segredo));
        var veio = Encoding.ASCII.GetBytes(recebida.Trim());
        return CryptographicOperations.FixedTimeEquals(esperada, veio);
    }
}
