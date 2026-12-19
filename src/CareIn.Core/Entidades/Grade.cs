namespace CareIn.Core.Entidades;

/// <summary>===================== A GRADE SEMANAL =====================
///
/// Um turno de um dia da semana: "segunda, 08:00–12:00". Vários turnos no mesmo dia formam manhã e
/// tarde, e o intervalo de almoço é o buraco entre eles. A hora é de PAREDE, no fuso da clínica:
/// "08:00" continua 08:00 o ano todo, mesmo que o fuso mude de horário de verão. Por isso a grade
/// guarda `time` e não instante — o instante nasce quando um dia concreto é montado.
/// ======================================================================</summary>
public class GradeTurno : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ProfissionalId { get; set; }

    /// <summary>0 = domingo … 6 = sábado (como `DayOfWeek`).</summary>
    public int DiaSemana { get; set; }
    public TimeOnly Inicio { get; set; }
    public TimeOnly Fim { get; set; }

    /// <summary>A especialidade que o profissional atende NESTE turno (uma das dele). Nula = todas, como
    /// era antes: grade antiga continua valendo igual. A trava anti-duplo não olha isto: é por profissional.</summary>
    public long? EspecialidadeId { get; set; }

    /// <summary>Sala deste turno, quando difere da sala do profissional. Nula = a do profissional.</summary>
    public string? Sala { get; set; }
}

/// <summary>Exceção de UM dia, sem tocar na grade: "na sexta 12/06 só de manhã". Os turnos dela
/// SUBSTITUEM os da semana naquele dia; sem turno nenhum, o profissional não atende no dia.</summary>
public class ExcecaoGrade : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ProfissionalId { get; set; }
    public DateOnly Data { get; set; }
    public string? Motivo { get; set; }
    public DateTime CriadoEm { get; set; }
    public List<ExcecaoGradeTurno> Turnos { get; set; } = [];
}

public class ExcecaoGradeTurno : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ExcecaoId { get; set; }
    public TimeOnly Inicio { get; set; }
    public TimeOnly Fim { get; set; }
}

public enum TipoBloqueio { Ferias, Congresso, Sala, Outro }
public enum RecorrenciaBloqueio { Nenhuma, Semanal, Anual }

/// <summary>===================== BLOQUEIO =====================
///
/// Período em que não se marca: férias, congresso, sala indisponível. Do profissional, ou da clínica
/// inteira (`ProfissionalId` nulo). Guarda o INSTANTE (UTC) da primeira ocorrência; a recorrência
/// (semanal ou anual) repete a mesma hora de parede no fuso da clínica até `RecorrenteAte`
/// (inclusive), ou para sempre se nulo. A conta fica em `Tempo.Bloqueios`, pura e testada.
/// ======================================================================</summary>
public class Bloqueio : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long? ProfissionalId { get; set; }
    public TipoBloqueio Tipo { get; set; }
    public DateTime Inicio { get; set; }
    public DateTime Fim { get; set; }
    public string? Motivo { get; set; }
    public RecorrenciaBloqueio Recorrencia { get; set; }
    public DateOnly? RecorrenteAte { get; set; }
    public DateTime CriadoEm { get; set; }
    public long? CriadoPor { get; set; }
}

/// <summary>Feriado da clínica: o dia inteiro fechado para todos. Ponto de partida do `Feriado` do
/// Nexora, mas SEM linha global: cada clínica tem os seus (importa os nacionais do ano e ajusta),
/// porque linha sem clínica furaria o isolamento por convenção.</summary>
public class Feriado : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public DateOnly Data { get; set; }
    public string Nome { get; set; } = null!;
    public DateTime CriadoEm { get; set; }
}

public static class TextosGrade
{
    public static readonly MapaDeTexto<TipoBloqueio> Tipo = new(
        (TipoBloqueio.Ferias, "ferias"), (TipoBloqueio.Congresso, "congresso"),
        (TipoBloqueio.Sala, "sala"), (TipoBloqueio.Outro, "outro"));

    public static readonly MapaDeTexto<RecorrenciaBloqueio> Recorrencia = new(
        (RecorrenciaBloqueio.Nenhuma, "nenhuma"), (RecorrenciaBloqueio.Semanal, "semanal"),
        (RecorrenciaBloqueio.Anual, "anual"));
}
