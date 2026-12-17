using System.Globalization;
using System.Text;

namespace CareIn.Core.Confirmacao;

public enum IntencaoResposta { Confirmar, Cancelar, Remarcar, Ambigua }

/// <summary>===================== A RESPOSTA DO PACIENTE AO LEMBRETE (SEM IA) =====================
///
/// Determinístico e conservador: a mensagem inteira, sem acento, pontuação e emoji de cortesia,
/// tem de dizer UMA coisa só. "1", "sim", "confirmo", "sim, confirmo, obrigada!" confirmam; "2",
/// "cancelar" cancelam; "3", "remarcar", "quero remarcar" remarcam. Qualquer palavra que não esteja
/// nas listas, ou duas intenções na mesma mensagem ("confirmo mas queria remarcar"), é AMBÍGUA — e
/// ambígua vai para a recepção, sem robô respondendo.
///
/// Cancelar é o gesto que custa caro errar: "não" sozinho não cancela (pode ser "não sei", "não
/// recebi"); só as palavras de cancelar ou o "2".
/// ======================================================================================</summary>
public static class InterpretadorResposta
{
    public const int MaxCaracteres = 80;

    private static readonly HashSet<string> Confirmar =
    [
        "1", "sim", "confirmo", "confirmar", "confirmado", "confirmada", "confirma", "ok", "okay", "certo",
        "combinado", "estarei", "irei", "vou", "presente", "positivo", "👍", "✅"
    ];

    private static readonly HashSet<string> Cancelar =
    [
        "2", "cancelar", "cancela", "cancelo", "cancelada", "cancelado", "desmarcar", "desmarca", "desmarco"
    ];

    private static readonly HashSet<string> Remarcar =
    [
        "3", "remarcar", "remarca", "remarco", "reagendar", "reagenda", "reagendo", "remarcacao", "reagendamento"
    ];

    /// <summary>Palavras que não mudam o sentido: cortesia, "quero", "pode", "a consulta".</summary>
    private static readonly HashSet<string> Neutras =
    [
        "oi", "ola", "bom", "boa", "dia", "tarde", "noite", "obrigado", "obrigada", "obg", "grato", "grata",
        "pode", "quero", "queria", "gostaria", "de", "a", "o", "minha", "consulta", "por", "favor", "pf", "pfv",
        "sim", "sera", "eu", "la", "estarei", "tudo", "bem", "e", "isso", "opcao", "🙏", "😊", "🙂"
    ];

    public static IntencaoResposta Interpretar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto) || texto.Length > MaxCaracteres) return IntencaoResposta.Ambigua;

        var achadas = new HashSet<IntencaoResposta>();
        var temSim = false;
        foreach (var palavra in Palavras(texto))
        {
            if (Cancelar.Contains(palavra)) achadas.Add(IntencaoResposta.Cancelar);
            else if (Remarcar.Contains(palavra)) achadas.Add(IntencaoResposta.Remarcar);
            else if (palavra == "sim") temSim = true;
            else if (Confirmar.Contains(palavra)) achadas.Add(IntencaoResposta.Confirmar);
            else if (!Neutras.Contains(palavra)) return IntencaoResposta.Ambigua;
        }
        // "sim" confirma sozinho; ao lado de cancelar/remarcar ("sim, quero remarcar") só concorda.
        if (achadas.Count == 0 && temSim) return IntencaoResposta.Confirmar;
        return achadas.Count == 1 ? achadas.First() : IntencaoResposta.Ambigua;
    }

    /// <summary>Minúsculas, sem acento; pontuação vira espaço; emoji fica como palavra própria.</summary>
    internal static IEnumerable<string> Palavras(string texto)
    {
        var semAcento = new StringBuilder();
        foreach (var ch in texto.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                semAcento.Append(ch);

        var palavras = new List<string>();
        var atual = new StringBuilder();
        var e = StringInfo.GetTextElementEnumerator(semAcento.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant());
        while (e.MoveNext())
        {
            var el = (string)e.Current;
            if (el.Length == 1 && char.IsLetterOrDigit(el[0])) { atual.Append(el); continue; }
            if (atual.Length > 0) { palavras.Add(atual.ToString()); atual.Clear(); }
            // Um símbolo (emoji) conta como palavra; espaço e pontuação, não. Variação de emoji (️) cai fora.
            var limpo = el.Replace("\uFE0F", "");
            if (limpo.Length > 0 && !char.IsWhiteSpace(limpo[0]) && !char.IsPunctuation(limpo[0]) && limpo.Any(c => !char.IsAscii(c)))
                palavras.Add(limpo);
        }
        if (atual.Length > 0) palavras.Add(atual.ToString());
        return palavras;
    }
}
