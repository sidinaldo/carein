using System.Globalization;
using System.Text.RegularExpressions;

namespace CareIn.Core.Implantacao;

/// <summary>`AnoSuposto`: a data veio sem ano e vale a próxima vez que ela acontece.</summary>
public sealed record DataEHoraLidas(DateOnly? Data, TimeOnly? Hora, string? ErroData, string? ErroHora, bool AnoSuposto);

/// <summary>===================== DIA E HORA COMO AS AGENDAS ESCREVEM =====================
/// Junto ("12/01/2027 14:30") ou separado, com o dia da semana na frente, "14h30", ou o número que o Excel usa
/// (46034 é o dia; 0.604166 é a hora; 46034.604166 é os dois). O que não se lê vira erro, nunca um palpite.
/// ================================================================================</summary>
public static partial class DataEHoraDaPlanilha
{
    private const string DataInvalida = "Data inválida. Ex.: 15/01/2027.";
    private const string HoraInvalida = "Hora inválida. Ex.: 14:30.";

    [GeneratedRegex(@"^(?:[a-zç]{3,}(?:-feira)?\.?,?\s+)?(?:(?<a>\d{4})-(?<m>\d{1,2})-(?<d>\d{1,2})|(?<d>\d{1,2})[/.-](?<m>\d{1,2})(?:[/.-](?<a>\d{4}|\d{2}))?)(?:(?:\s*,)?(?:\s+(?:as\s+)?|t)(?<h>.+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Data();

    [GeneratedRegex(@"^(?<h>\d{1,2})(?:\s?h\s?|:)?(?:(?<=[h:]\s?)(?<m>\d{2}))?(?::\d{2}(?:\.\d+)?)?\s*(?:hs|hrs|horas|h|min)?\s*(?<p>am|pm)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Hora();

    public static DataEHoraLidas Ler(string? data, string? hora, DateOnly hoje)
    {
        var d = Limpo(data);
        var h = Limpo(hora);
        DateOnly? dia = null;
        var anoSuposto = false;
        string? erroData = null, horaDaData = null;
        TimeOnly? daSerie = null;

        if (d.Length == 0) erroData = "Informe a data.";
        else if (Serie(d) is { } serie && serie is >= 367 and < 100_000)
        {
            dia = new DateOnly(1899, 12, 30).AddDays((int)serie);
            if (serie % 1 != 0) (dia, daSerie) = Fracao(dia.Value, serie % 1);
        }
        else if (Data().Match(d) is { Success: true } m)
        {
            var (diaDoMes, mes) = (Numero(m, "d"), Numero(m, "m"));
            anoSuposto = !m.Groups["a"].Success;
            var ano = anoSuposto ? hoje.Year : Numero(m, "a") is var a && a < 100 ? 2000 + a : a;
            dia = Dia(ano, mes, diaDoMes);
            // Sem ano, é a próxima vez que esse dia acontece (29/02 pode não existir neste ano).
            if (anoSuposto && (dia is null || dia < hoje)) dia = Dia(ano + 1, mes, diaDoMes);
            horaDaData = m.Groups["h"].Success ? m.Groups["h"].Value : null;
            if (dia is null) erroData = DataInvalida;
        }
        else erroData = DataInvalida;

        // A hora na própria coluna vence. O Excel grava "data com hora 00:00" quando só há data.
        if (h.Length > 0)
        {
            // A coluna Hora pode trazer a data junto ("15/01/2027 14:30" ou o número do Excel): vale só a hora.
            if (Serie(h) is { } s && s >= 367 && s % 1 != 0) return Pronto(Fracao(hoje, s % 1).Hora);
            if (Data().Match(h) is { Success: true } m && m.Groups["h"].Success) h = m.Groups["h"].Value;
            return Pronto(LerHora(h));
        }
        if (daSerie is not null) return Pronto(daSerie);
        if (horaDaData is not null) return Pronto(LerHora(horaDaData));
        return new(dia, null, erroData, erroData == DataInvalida ? null : "Informe a hora.", anoSuposto);

        DataEHoraLidas Pronto(TimeOnly? t) => new(dia, t, erroData, t is null ? HoraInvalida : null, anoSuposto);
    }

    /// <summary>"14:30", "14h30", "14h", "9", "1430" ou a fração do dia do Excel.</summary>
    public static TimeOnly? LerHora(string? texto)
    {
        var t = Limpo(texto);
        if (t.Contains('.') && Serie(t) is { } f && f is >= 0 and < 1) return Fracao(default, f).Hora;
        if (t.Length is 3 or 4 && t.All(char.IsAsciiDigit)) t = $"{t[..^2]}:{t[^2..]}";
        if (Hora().Match(t) is not { Success: true } m) return null;
        var (h, min) = (Numero(m, "h"), m.Groups["m"].Success ? Numero(m, "m") : 0);
        if (m.Groups["p"].Success)
        {
            if (h is 0 or > 12) return null;
            h = h % 12 + (m.Groups["p"].Value == "pm" ? 12 : 0);
        }
        return h < 24 && min < 60 ? new TimeOnly(h, min) : null;
    }

    /// <summary>"30", "30 min", "0:30", "1h", "1h30" ou a fração do dia do Excel. Nulo = não se lê.</summary>
    public static int? LerDuracao(string? texto)
    {
        var t = Limpo(texto);
        if (t.Contains('.') && Serie(t) is { } f && f is > 0 and < 1) return (int)Math.Round(f * 1440);
        var so = t.Replace("minutos", "").Replace("min", "").Trim();
        if (so.Length is > 0 and < 4 && so.All(char.IsAsciiDigit)) return int.Parse(so, CultureInfo.InvariantCulture);
        return (t.Contains('h') || t.Contains(':')) && LerHora(t) is { } h ? h.Hour * 60 + h.Minute : null;
    }

    private static (DateOnly Dia, TimeOnly Hora) Fracao(DateOnly dia, decimal parte)
    {
        var minutos = (int)Math.Round(parte * 1440);
        return minutos == 1440 ? (dia.AddDays(1), TimeOnly.MinValue) : (dia, new TimeOnly(minutos / 60, minutos % 60));
    }

    private static decimal? Serie(string t) =>
        decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;
    private static int Numero(Match m, string grupo) => int.Parse(m.Groups[grupo].Value, CultureInfo.InvariantCulture);
    private static DateOnly? Dia(int ano, int mes, int dia) =>
        ano is >= 1900 and <= 9998 && mes is >= 1 and <= 12 && dia >= 1 && dia <= DateTime.DaysInMonth(ano, mes) ? new DateOnly(ano, mes, dia) : null;
    private static string Limpo(string? s) => TextoSemAcento.De(s ?? "");
}
