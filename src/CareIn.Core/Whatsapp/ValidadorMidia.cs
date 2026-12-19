using System.Globalization;
using CareIn.Core.Entidades;

namespace CareIn.Core.Whatsapp;

/// <summary>O teto de mídia do canal, copiado do Nexora, e a LISTA FECHADA de tipos que a clínica
/// guarda do que chega pelo WhatsApp (decisão do Muse: limite de tamanho e de tipo).
///
/// ⚠️ O TIPO É O DO CONTEÚDO, NÃO O ANUNCIADO. O mime do webhook e o nome do arquivo vêm de quem
/// mandou; o que decide é a assinatura dos primeiros bytes (`DetectarTipo`). Um executável chamado
/// "exame.pdf" não tem o cabeçalho de PDF e é recusado.</summary>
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

    /// <summary>O que entra: foto, áudio (inclusive nota de voz), vídeo e PDF — exame, receita,
    /// pedido médico. Documento do Office, compactado e o resto ficam de fora.</summary>
    public static readonly IReadOnlyList<string> TiposPermitidos =
    [
        "image/jpeg", "image/png", "image/webp",
        "audio/ogg", "audio/mpeg", "audio/mp4", "audio/amr",
        "video/mp4", "video/3gpp",
        "application/pdf"
    ];

    public const string TipoNaoPermitido =
        "Este tipo de arquivo não é guardado pelo CareIn. Aceitos: foto, áudio, vídeo e PDF.";

    /// <summary>O tipo pelo conteúdo, entre os permitidos, ou nulo. `anunciado` só desempata o que a
    /// assinatura não separa (o contêiner MP4 serve a áudio e a vídeo).</summary>
    public static string? DetectarTipo(ReadOnlySpan<byte> b, string? anunciado)
    {
        static bool Em(ReadOnlySpan<byte> b, int inicio, string ascii)
        {
            if (b.Length < inicio + ascii.Length) return false;
            for (var i = 0; i < ascii.Length; i++)
                if (b[inicio + i] != (byte)ascii[i]) return false;
            return true;
        }

        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 8 && b[0] == 0x89 && Em(b, 1, "PNG\r\n")) return "image/png";
        if (Em(b, 0, "RIFF") && Em(b, 8, "WEBP")) return "image/webp";
        if (Em(b, 0, "OggS")) return "audio/ogg";
        if (Em(b, 0, "#!AMR")) return "audio/amr";
        if (Em(b, 0, "%PDF-")) return "application/pdf";
        if (Em(b, 0, "ID3") || (b.Length >= 2 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0)) return "audio/mpeg";
        if (Em(b, 4, "ftyp"))
        {
            if (Em(b, 8, "3gp")) return "video/3gpp";
            if (Em(b, 8, "M4A") || (Normalizar(anunciado)?.StartsWith("audio/", StringComparison.Ordinal) ?? false))
                return "audio/mp4";
            return "video/mp4";
        }

        return null;
    }

    // ==================================================================== o que a recepção ENVIA

    /// <summary>Foto pela API oficial: a Meta aceita até 5 MB (o resto do teto é 16 MB).</summary>
    public const long LimiteFotoOficialBytes = 5L * 1024 * 1024;

    /// <summary>Legenda de foto ou PDF: o teto do WhatsApp.</summary>
    public const int TetoLegenda = 1024;

    /// <summary>O que a recepção manda pela conversa (pedido do Muse): foto, PDF e áudio. Vídeo e WebP
    /// ficam de fora — a Meta não aceita WebP como foto, e vídeo não é caso da recepção.</summary>
    public static readonly IReadOnlyDictionary<string, (TipoMidia Tipo, string MediaType, string Extensao)> ParaEnviar =
        new Dictionary<string, (TipoMidia, string, string)>
        {
            ["image/jpeg"] = (TipoMidia.Imagem, "image", ".jpg"),
            ["image/png"] = (TipoMidia.Imagem, "image", ".png"),
            ["application/pdf"] = (TipoMidia.Documento, "document", ".pdf"),
            ["audio/mpeg"] = (TipoMidia.Audio, "audio", ".mp3"),
            ["audio/ogg"] = (TipoMidia.Audio, "audio", ".ogg"),
            ["audio/mp4"] = (TipoMidia.Audio, "audio", ".m4a"),
            ["audio/amr"] = (TipoMidia.Audio, "audio", ".amr")
        };

    public const string TipoNaoEnviavel =
        "Este arquivo não sai pela conversa. Dá para enviar foto (JPG ou PNG), PDF ou áudio (MP3, M4A, OGG).";
}
