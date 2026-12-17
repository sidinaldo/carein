namespace CareIn.Core.Tempo;

/// <summary>O banco guarda UTC; a clínica vive no fuso dela. Toda conversão passa por aqui para
/// não haver dois jeitos de fazer a mesma conta (e um deles errado no dia de mudar de fuso).</summary>
public static class HorarioDaClinica
{
    public static TimeZoneInfo Fuso(string fusoIana) => TimeZoneInfo.FindSystemTimeZoneById(fusoIana);

    public static bool FusoValido(string? fusoIana)
    {
        if (string.IsNullOrWhiteSpace(fusoIana)) return false;
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(fusoIana); return true; }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
    }

    /// <summary>UTC → hora local da clínica.</summary>
    public static DateTime ParaLocal(DateTime utc, string fusoIana) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Fuso(fusoIana));

    /// <summary>Hora local da clínica → UTC, para gravar.</summary>
    public static DateTime ParaUtc(DateTime local, string fusoIana) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Fuso(fusoIana));
}
