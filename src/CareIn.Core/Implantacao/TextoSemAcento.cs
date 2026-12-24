using System.Globalization;
using System.Text;

namespace CareIn.Core.Implantacao;

/// <summary>Para comparar nomes e títulos de planilha: sem acento, em minúsculas e com um espaço só.</summary>
public static class TextoSemAcento
{
    public static string De(string s) => string.Join(' ', new string(s.ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
