using System.Security.Cryptography;
using System.Text;

namespace CareIn.Core.Planos;

/// <summary>`Cobranca:*`. DESLIGADA por padrão: sem `Ligada`, nenhuma cobrança nasce e o webhook "não
/// existe" (404). Liga-se só quando houver preço definido (decisão do Sidinaldo).</summary>
public sealed class OpcoesCobranca
{
    public bool Ligada { get; set; }

    /// <summary>O token do webhook cadastrado no Asaas (32 a 255 caracteres, sem espaço, NÃO é a chave
    /// da API). O Asaas o devolve intacto no cabeçalho `asaas-access-token`. Só em user-secrets/.env.</summary>
    public string? SegredoWebhook { get; set; }
}

/// <summary>`Asaas:*` — o gateway escolhido pelo Sidinaldo (2026-12-17).</summary>
public sealed class OpcoesAsaas
{
    public const string Sandbox = "https://api-sandbox.asaas.com/v3/";
    public const string Producao = "https://api.asaas.com/v3/";

    /// <summary>Chave da API da conta Asaas da SoftIO (cabeçalho `access_token`). Só em user-secrets/.env.</summary>
    public string? ChaveApi { get; set; }

    /// <summary>Padrão: o SANDBOX. Produção só por configuração explícita.</summary>
    public string UrlBase { get; set; } = Sandbox;

    /// <summary>Dias até o vencimento da cobrança criada.</summary>
    public int DiasParaVencer { get; set; } = 3;
}

/// <summary>Quem paga: a clínica, como cliente do CareIn no gateway. `IdNoGateway` nulo = criar.</summary>
public sealed record ClienteDeCobranca(long ClinicaId, string Nome, string Documento, string? Email, string? IdNoGateway);

/// <summary>A primeira mensalidade, quando o gateway já a gerou: onde o dono paga.</summary>
public sealed record MensalidadeNoGateway(string IdNoGateway, int ValorCentavos, DateOnly Vencimento, string? UrlPagamento);

/// <summary>A assinatura recorrente criada no gateway.</summary>
public sealed record AssinaturaNoGateway(string IdAssinatura, string IdCliente, MensalidadeNoGateway? Primeira);

/// <summary>===================== A PORTA DO GATEWAY DE PAGAMENTO =====================
/// Como o canal de WhatsApp (`IClienteWhatsApp`), a cobrança fala com o gateway SÓ por aqui (decisão
/// do Muse): trocar o Asaas por outro é escrever outro adaptador, sem mexer em plano, vencimento ou
/// webhook interno. Implementação: `GatewayAsaas`; sem cobrança ligada, `GatewayNaoConfigurado`.
///
/// Modelo: UMA assinatura mensal por clínica no gateway, com a forma de pagamento em aberto (Pix,
/// boleto ou cartão, escolhida pelo dono na página do gateway), a régua de cobrança do gateway
/// avisando o vencimento. Cada mês o gateway gera uma mensalidade e avisa pelo webhook.
///
/// ⚠️ O VALOR vem do servidor (preço do plano no catálogo). Nada que o cliente mande entra aqui.
/// =============================================================================</summary>
public interface IGatewayCobranca
{
    /// <summary>Assinatura recorrente: `anual` = um pagamento por ano (anual à vista); senão mensal.</summary>
    Task<AssinaturaNoGateway> AssinarAsync(ClienteDeCobranca cliente, string referencia, int valorCentavos,
        string descricao, DateOnly primeiroVencimento, CancellationToken ct, bool anual = false);

    /// <summary>Cobrança avulsa ao cliente já criado (adicional proporcional do anual, acerto do desconto).</summary>
    Task<MensalidadeNoGateway> CobrarAvulsoAsync(string idCliente, string referencia, int valorCentavos, string descricao,
        DateOnly vencimento, CancellationToken ct);

    /// <summary>Devolve parte (ou todo) de um pagamento recebido.</summary>
    Task EstornarAsync(string idPagamento, int valorCentavos, CancellationToken ct);

    /// <summary>A assinatura não gera cobrança depois deste dia (anual que não renova).</summary>
    Task DefinirFimAsync(string idAssinatura, DateOnly ultimoDia, CancellationToken ct);

    /// <summary>Muda o valor de UMA cobrança já gerada e ainda em aberto (crédito abatido na renovação).</summary>
    Task AlterarValorPagamentoAsync(string idPagamento, int valorCentavos, CancellationToken ct);

    /// <summary>Remove uma cobrança em aberto (a forma de pagamento mudou antes do vencimento dela).</summary>
    Task RemoverPagamentoAsync(string idPagamento, CancellationToken ct);

    Task CancelarAssinaturaAsync(string idAssinatura, CancellationToken ct);

    /// <summary>Muda o valor da assinatura (profissional adicional entrou ou saiu), inclusive das
    /// mensalidades ainda em aberto.</summary>
    Task AlterarValorAsync(string idAssinatura, int valorCentavos, CancellationToken ct);
}

public enum EventoDePagamento { Criado, Pago, Outro }

/// <summary>O aviso do gateway, já traduzido pelo adaptador para o contrato do CareIn.</summary>
public sealed record AvisoDePagamento(
    EventoDePagamento Evento, string IdPagamento, string? IdAssinatura, int ValorCentavos, DateOnly? Vencimento, string? UrlPagamento);

/// <summary>O Asaas NÃO assina o webhook: manda o token cadastrado, igual, no cabeçalho
/// `asaas-access-token`. Comparação em tempo constante; token vazio nunca confere.</summary>
public static class TokenWebhookCobranca
{
    public const string Cabecalho = "asaas-access-token";

    public static bool Confere(string? recebido, string? esperado)
    {
        if (string.IsNullOrEmpty(esperado) || string.IsNullOrEmpty(recebido)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(recebido), Encoding.UTF8.GetBytes(esperado));
    }
}

/// <summary>CPF ou CNPJ, só dígitos, com dígito verificador conferido.</summary>
public static class DocumentoFiscal
{
    public static string? Normalizar(string? texto)
    {
        var d = new string((texto ?? "").Where(char.IsAsciiDigit).ToArray());
        return d.Length switch
        {
            11 when CpfValido(d) => d,
            14 when CnpjValido(d) => d,
            _ => null
        };
    }

    public static string Formatar(string d) => d.Length == 11
        ? $"{d[..3]}.{d[3..6]}.{d[6..9]}-{d[9..]}"
        : $"{d[..2]}.{d[2..5]}.{d[5..8]}/{d[8..12]}-{d[12..]}";

    private static bool CpfValido(string d)
    {
        if (d.Distinct().Count() == 1) return false;
        return Dv(d, 9, i => 10 - i) == d[9] - '0' && Dv(d, 10, i => 11 - i) == d[10] - '0';
    }

    private static bool CnpjValido(string d)
    {
        if (d.Distinct().Count() == 1) return false;
        int[] p1 = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2], p2 = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
        return Dv(d, 12, i => p1[i]) == d[12] - '0' && Dv(d, 13, i => p2[i]) == d[13] - '0';
    }

    private static int Dv(string d, int n, Func<int, int> peso)
    {
        var soma = 0;
        for (var i = 0; i < n; i++) soma += (d[i] - '0') * peso(i);
        var resto = soma % 11;
        return resto < 2 ? 0 : 11 - resto;
    }
}
