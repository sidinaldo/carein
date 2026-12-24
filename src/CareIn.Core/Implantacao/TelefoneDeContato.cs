using CareIn.Core.Whatsapp;

namespace CareIn.Core.Implantacao;

/// <summary>`Celular` já na chave do WhatsApp (55 + DDD + 9 dígitos). `Fixo`, formatado, só quando não há celular.</summary>
public sealed record TelefoneLido(string? Celular, string? Fixo, string? Erro, IReadOnlyList<string> Avisos);

/// <summary>===================== O TELEFONE DE UMA LISTA IMPORTADA =====================
/// Mais exigente que o cadastro um a um, porque aqui ninguém olha número por número: DDD que não existe,
/// número de fora do Brasil e celular sem o 9 no lugar certo viram erro na linha, nunca um número inventado.
///
/// Uma célula pode trazer mais de um telefone ("99999-0000 / 3222-1100"): vale o primeiro celular. O fixo não
/// recebe WhatsApp, então não vira o telefone do paciente.
/// =============================================================================</summary>
public static class TelefoneDeContato
{
    private static readonly HashSet<string> Ddds =
    [
        "11", "12", "13", "14", "15", "16", "17", "18", "19", "21", "22", "24", "27", "28", "31", "32", "33", "34", "35", "37", "38",
        "41", "42", "43", "44", "45", "46", "47", "48", "49", "51", "53", "54", "55", "61", "62", "63", "64", "65", "66", "67", "68", "69",
        "71", "73", "74", "75", "77", "79", "81", "82", "83", "84", "85", "86", "87", "88", "89", "91", "92", "93", "94", "95", "96", "97", "98", "99"
    ];
    private static readonly string[] Separadores = [":::", "/", ";", ",", "|", "\n", " ou ", " e "];

    public static bool DddExiste(string? ddd) => ddd is not null && Ddds.Contains(ddd);

    public static TelefoneLido Ler(string? texto, string? dddPadrao)
    {
        if (string.IsNullOrWhiteSpace(texto)) return new(null, null, null, []);
        var partes = texto.Split(Separadores, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => p.Any(char.IsAsciiDigit)).Select(p => Um(p, dddPadrao)).ToList();
        if (partes.Count == 0) return Falhou("Isto não é um telefone. Use DDD e número, como (84) 98888-7777.");

        var celulares = partes.Where(p => p.Celular is not null).DistinctBy(p => p.Celular).ToList();
        if (celulares.Count == 0) return partes.FirstOrDefault(p => p.Fixo is not null) ?? partes[0];
        return celulares.Count == 1 ? celulares[0]
            : celulares[0] with { Avisos = [.. celulares[0].Avisos, $"Tem {celulares.Count} celulares: vale o primeiro."] };
    }

    private static TelefoneLido Um(string texto, string? dddPadrao)
    {
        var d = new string(texto.Where(char.IsAsciiDigit).ToArray());
        var internacional = texto.TrimStart('(', ' ').StartsWith('+') || d.StartsWith("00", StringComparison.Ordinal);
        d = d.TrimStart('0');
        if (internacional && !d.StartsWith("55", StringComparison.Ordinal)) return Falhou("Número de fora do Brasil. Informe um celular com DDD.");
        if (d.Length is 12 or 13 && d.StartsWith("55", StringComparison.Ordinal)) d = d[2..];

        var avisos = new List<string>();
        if (d.Length is 8 or 9)
        {
            if (!DddExiste(dddPadrao)) return Falhou("Falta o DDD. Ex.: (84) 98888-7777.");
            d = dddPadrao + d;
            avisos.Add($"Estava sem DDD: entra com {dddPadrao}.");
        }
        if (d.Length is not (10 or 11)) return Falhou("Número incompleto ou com dígitos a mais. Ex.: (84) 98888-7777.");
        var (ddd, numero) = (d[..2], d[2..]);
        if (!Ddds.Contains(ddd)) return Falhou($"O DDD {ddd} não existe.");
        if (numero.Distinct().Count() == 1) return Falhou("Este número não é um telefone de verdade.");
        if (numero.Length == 9 && numero[0] != '9') return Falhou("Celular tem 9 dígitos e começa com 9. Confira o número.");
        if (numero.Length == 8)
        {
            if (numero[0] is '0' or '1') return Falhou("Este número não é um telefone de verdade.");
            if (numero[0] is >= '2' and <= '5') return new(null, $"({ddd}) {numero[..4]}-{numero[4..]}", null, avisos);
            avisos.Add("Estava sem o 9 da frente: entra com ele.");
        }
        return new(CanonicalizadorTelefone.Chave(ddd + numero), null, null, avisos);
    }

    private static TelefoneLido Falhou(string erro) => new(null, null, erro, []);
}
