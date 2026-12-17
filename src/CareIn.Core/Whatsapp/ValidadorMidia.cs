using System.Globalization;

namespace CareIn.Core.Whatsapp;

/// <summary>O teto de mídia do canal, copiado do Nexora. A lista fechada de tipos (o que a clínica
/// guarda do que o paciente manda) entra com a recepção de mídia, no bloco 5.</summary>
public static class ValidadorMidia
{
    /// <summary>16 MB — o próprio teto do WhatsApp para mídia. Adotar o mesmo limite evita recusar
    /// arquivo que o WhatsApp aceitou entregar.</summary>
    public const long TamanhoMaximoBytes = 16L * 1024 * 1024;

    /// <summary>O mime do WhatsApp costuma vir com parâmetros ("audio/ogg; codecs=opus").</summary>
    public static string? Normalizar(string? mime)
    {
        if (string.IsNullOrWhiteSpace(mime)) return null;
        var corte = mime.IndexOf(';');
        return (corte > 0 ? mime[..corte] : mime).Trim().ToLowerInvariant();
    }

    public static bool TamanhoOk(long bytes) => bytes > 0 && bytes <= TamanhoMaximoBytes;

    /// <summary>Bytes em MB para a mensagem, com uma casa e na escrita brasileira: "16", "16,4".
    /// Arredonda para CIMA: um byte a mais que o limite tem de aparecer maior que ele.</summary>
    public static string Megas(long bytes) =>
        (Math.Ceiling(bytes * 10.0 / (1024 * 1024)) / 10.0)
            .ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"));
}
