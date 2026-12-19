using CareIn.Core.Entidades;

namespace CareIn.Core.Tempo;

/// <summary>Um intervalo de hora de parede no fuso da clínica, [Inicio, Fim).</summary>
public readonly record struct IntervaloLocal(DateTime Inicio, DateTime Fim)
{
    public bool Cruza(IntervaloLocal outro) => Inicio < outro.Fim && outro.Inicio < Fim;
}

/// <summary>Um turno da grade semanal com o que ele carrega além do horário: a especialidade (nula =
/// todas) e a sala (nula = a do profissional).</summary>
public sealed record TurnoDaGrade(int DiaSemana, TimeOnly Inicio, TimeOnly Fim, long? EspecialidadeId = null, string? Sala = null);

/// <summary>===================== GRADE POR ESPECIALIDADE E SALA =====================
///
/// Quem atende Cardiologia de manhã e Clínica Geral à tarde liga cada turno a uma especialidade. Turno
/// sem especialidade vale para todas (era assim antes; grade antiga não muda). Sem especialidade pedida
/// (recepção em "Todas"), vale a grade inteira. A trava anti-duplo é por profissional e não passa
/// por aqui. A sala de uma consulta é a do turno onde ela começa, ou a do profissional.
/// ======================================================================</summary>
public static class GradeDaEspecialidade
{
    public static IEnumerable<TurnoDaGrade> Filtrar(IEnumerable<TurnoDaGrade> grade, long? especialidadeId) =>
        especialidadeId is { } id ? grade.Where(t => t.EspecialidadeId is null || t.EspecialidadeId == id) : grade;

    /// <summary>A sala de quem começa em `inicioLocal`. Dia de exceção não tem turno da semana: vale a
    /// sala do profissional. Fora de qualquer turno (encaixe): também a do profissional.</summary>
    public static string? Sala(DateTime inicioLocal, IEnumerable<TurnoDaGrade> grade, bool diaDeExcecao, string? salaDoProfissional)
    {
        if (diaDeExcecao) return Limpa(salaDoProfissional);
        var hora = TimeOnly.FromDateTime(inicioLocal);
        var turno = grade.FirstOrDefault(t => t.DiaSemana == (int)inicioLocal.DayOfWeek && t.Inicio <= hora && hora < t.Fim);
        return Limpa(turno?.Sala) ?? Limpa(salaDoProfissional);
    }

    private static string? Limpa(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>===================== QUANDO O PROFISSIONAL ATENDE NUM DIA =====================
///
/// Funções PURAS (sem EF, sem relógio): o motor de slots do bloco 4 parte daqui.
///   1. turnos do dia = os da exceção daquele dia, se houver; senão, os da grade semanal;
///   2. feriado da clínica fecha o dia todo;
///   3. cada bloqueio (do profissional ou da clínica), já expandido na recorrência, recorta os turnos.
/// ======================================================================</summary>
public static class Disponibilidade
{
    public static IReadOnlyList<IntervaloLocal> TurnosDoDia(
        DateOnly data, IEnumerable<(int DiaSemana, TimeOnly Inicio, TimeOnly Fim)> grade,
        IEnumerable<(TimeOnly Inicio, TimeOnly Fim)>? turnosDaExcecao)
    {
        var turnos = turnosDaExcecao is not null
            ? turnosDaExcecao
            : grade.Where(g => g.DiaSemana == (int)data.DayOfWeek).Select(g => (g.Inicio, g.Fim));
        return turnos.OrderBy(t => t.Item1)
            .Select(t => new IntervaloLocal(data.ToDateTime(t.Item1), data.ToDateTime(t.Item2)))
            .ToList();
    }

    /// <summary>Os turnos menos os bloqueios: o que sobra é onde a agenda pode oferecer horário.</summary>
    public static IReadOnlyList<IntervaloLocal> Livre(IReadOnlyList<IntervaloLocal> turnos, IEnumerable<IntervaloLocal> bloqueios)
    {
        var livres = turnos.ToList();
        foreach (var b in bloqueios.OrderBy(b => b.Inicio))
        {
            var proximos = new List<IntervaloLocal>();
            foreach (var t in livres)
            {
                if (!t.Cruza(b)) { proximos.Add(t); continue; }
                if (t.Inicio < b.Inicio) proximos.Add(new IntervaloLocal(t.Inicio, b.Inicio));
                if (b.Fim < t.Fim) proximos.Add(new IntervaloLocal(b.Fim, t.Fim));
            }
            livres = proximos;
        }
        return livres;
    }

    /// <summary>O dia inteiro de um profissional: turnos, menos feriado, menos bloqueios.</summary>
    public static IReadOnlyList<IntervaloLocal> DoDia(
        DateOnly data, IEnumerable<(int DiaSemana, TimeOnly Inicio, TimeOnly Fim)> grade,
        IEnumerable<(TimeOnly Inicio, TimeOnly Fim)>? turnosDaExcecao, bool feriado,
        IEnumerable<IntervaloLocal> bloqueiosDoDia)
    {
        if (feriado) return [];
        return Livre(TurnosDoDia(data, grade, turnosDaExcecao), bloqueiosDoDia);
    }
}

/// <summary>A expansão dos bloqueios recorrentes. A repetição é na hora de PAREDE da clínica: um
/// bloqueio semanal das 14h às 16h continua 14h–16h depois de uma mudança de fuso.</summary>
public static class Bloqueios
{
    /// <summary>As ocorrências do bloqueio que cruzam [de, ate), em hora local da clínica.</summary>
    public static IEnumerable<IntervaloLocal> Ocorrencias(
        DateTime inicioUtc, DateTime fimUtc, RecorrenciaBloqueio recorrencia, DateOnly? recorrenteAte,
        string fusoIana, DateTime deLocal, DateTime ateLocal)
    {
        var primeira = new IntervaloLocal(
            HorarioDaClinica.ParaLocal(inicioUtc, fusoIana), HorarioDaClinica.ParaLocal(fimUtc, fusoIana));
        var janela = new IntervaloLocal(deLocal, ateLocal);

        if (recorrencia == RecorrenciaBloqueio.Nenhuma)
        {
            if (primeira.Cruza(janela)) yield return primeira;
            yield break;
        }

        // Pula direto para perto da janela (sem iterar desde a primeira ocorrência).
        var duracao = primeira.Fim - primeira.Inicio;
        int n = 0;
        if (recorrencia == RecorrenciaBloqueio.Semanal && deLocal > primeira.Fim)
            n = Math.Max(0, (int)((deLocal - primeira.Fim).TotalDays / 7) - 1);
        else if (recorrencia == RecorrenciaBloqueio.Anual && deLocal > primeira.Fim)
            n = Math.Max(0, deLocal.Year - primeira.Inicio.Year - 1);

        for (; ; n++)
        {
            var inicio = recorrencia == RecorrenciaBloqueio.Semanal
                ? primeira.Inicio.AddDays(7 * n)
                : primeira.Inicio.AddYears(n);
            if (inicio >= ateLocal) yield break;
            if (recorrenteAte is { } ate && DateOnly.FromDateTime(inicio) > ate) yield break;
            var o = new IntervaloLocal(inicio, inicio + duracao);
            if (o.Cruza(janela)) yield return o;
        }
    }
}
