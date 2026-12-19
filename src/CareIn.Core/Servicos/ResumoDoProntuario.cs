using System.Globalization;
using System.Text;

namespace CareIn.Core.Servicos;

/// <summary>Um destaque do topo do prontuário: "Alergias: dipirona", com de onde veio.</summary>
public sealed record DestaqueProntuario(string Tipo, string Rotulo, string Valor, string Origem);

/// <summary>O topo do prontuário. `Alergias` nulo = nenhuma anamnese ASSINADA tem campo de alergia
/// respondido (a tela diz "não informadas", nunca "nenhuma").</summary>
public sealed record ResumoProntuarioDto(DestaqueProntuario? Alergias, IReadOnlyList<DestaqueProntuario> Destaques,
    string? UltimoRegistro, int Evolucoes, int Anamneses);

/// <summary>===================== O RESUMO DO TOPO DO PRONTUÁRIO =====================
///
/// Os campos da anamnese são da clínica (modelos livres), então o resumo reconhece o campo pelo RÓTULO
/// ou pela CHAVE: "alerg" = alergias; "medica"/"remedio" = medicamentos em uso; "doenc"/"condic"/
/// "comorb"/"cronic" = condições. Vale a anamnese ASSINADA mais recente que respondeu aquele campo:
/// rascunho não é fato clínico. Resposta "não" a alergia também é informação ("Nega alergias").
/// ===================================================================================</summary>
public static class ResumoDoProntuario
{
    private static readonly (string Tipo, string Rotulo, string[] Pedacos)[] Categorias =
    [
        ("alergias", "Alergias", ["alerg"]),
        ("medicamentos", "Medicamentos em uso", ["medica", "remedio"]),
        ("condicoes", "Condições", ["doenc", "condic", "comorb", "cronic"])
    ];

    public static ResumoProntuarioDto Montar(IReadOnlyList<RegistroClinicoDto> registros)
    {
        var assinadas = registros
            .Where(r => r.Tipo == "anamnese" && r.Estado == "assinado" && r.IntegridadeOk && r.Respostas is not null)
            .OrderByDescending(r => r.AssinadoEm, StringComparer.Ordinal).ToList();

        var achados = new List<DestaqueProntuario>();
        // Um campo serve a uma categoria só ("alergia a medicamento" é alergia, não medicamento em uso).
        var usados = new HashSet<(long, string)>();
        foreach (var (tipo, rotulo, pedacos) in Categorias)
        {
            foreach (var a in assinadas)
            {
                var campo = a.Respostas!.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Valor)
                    && !usados.Contains((a.Id, c.Chave))
                    && pedacos.Any(p => Normal(c.Rotulo).Contains(p, StringComparison.Ordinal) || Normal(c.Chave).Contains(p, StringComparison.Ordinal)));
                if (campo is null) continue;
                usados.Add((a.Id, campo.Chave));
                achados.Add(new DestaqueProntuario(tipo, rotulo, Valor(tipo, campo), $"Anamnese de {Data(a.AssinadoEm)} · {a.Profissional}"));
                break;
            }
        }

        var ultimo = registros.Where(r => r.Estado == "assinado")
            .OrderByDescending(r => r.AssinadoEm, StringComparer.Ordinal).FirstOrDefault();
        return new ResumoProntuarioDto(
            achados.FirstOrDefault(d => d.Tipo == "alergias"),
            achados.Where(d => d.Tipo != "alergias").ToList(),
            ultimo is null ? null : $"{(ultimo.Tipo == "anamnese" ? "Anamnese" : "Evolução")} de {Data(ultimo.AssinadoEm)} · {ultimo.Profissional}",
            registros.Count(r => r.Tipo == "evolucao"),
            registros.Count(r => r.Tipo == "anamnese"));
    }

    private static string Valor(string tipo, RespostaAnamnese c)
    {
        var v = c.Valor!.Trim();
        if (c.Tipo != "sim_nao") return v;
        return (tipo, v) switch
        {
            ("alergias", "nao") => "Nega alergias",
            (_, "nao") => "Não",
            (_, "sim") => $"Sim ({c.Rotulo})",
            _ => v
        };
    }

    /// <summary>"2026-12-18T10:30" → "18/12/2026".</summary>
    private static string Data(string? iso)
    {
        if (string.IsNullOrEmpty(iso) || iso.Length < 10) return "";
        return DateTime.TryParseExact(iso[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : iso;
    }

    private static string Normal(string? s)
    {
        var sb = new StringBuilder();
        foreach (var ch in (s ?? "").Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }
}
