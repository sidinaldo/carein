namespace CareIn.Core.Servicos;

// ===================== GRADE, EXCEÇÕES, BLOQUEIOS E FERIADOS (FASE 2, BLOCO 3) =====================
// Toda hora que entra e sai daqui é HORA LOCAL DA CLÍNICA, em texto: "08:30", "2027-03-01",
// "2027-03-01T14:00". O banco guarda instante; a conversão é do servidor, nunca da tela.

public sealed record TurnoSemanal(int DiaSemana, string Inicio, string Fim);
public sealed record GradeDto(long ProfissionalId, IReadOnlyList<TurnoSemanal> Turnos);
public sealed record AlteracaoGrade(IReadOnlyList<TurnoSemanal>? Turnos);

public sealed record Horario(string Inicio, string Fim);
public sealed record ExcecaoDto(string Data, string? Motivo, IReadOnlyList<Horario> Turnos);
/// <summary>`Turnos` vazio ou nulo = o profissional não atende no dia.</summary>
public sealed record DefinicaoExcecao(string? Motivo, IReadOnlyList<Horario>? Turnos);

public sealed record BloqueioDto(long Id, long? ProfissionalId, string? ProfissionalNome, string Tipo,
    string Inicio, string Fim, string? Motivo, string Recorrencia, string? RecorrenteAte);
/// <summary>`ProfissionalId` nulo = a clínica inteira. `Recorrencia`: nenhuma (padrão), semanal ou anual.</summary>
public sealed record NovoBloqueio(long? ProfissionalId, string Tipo, string Inicio, string Fim, string? Motivo,
    string? Recorrencia, string? RecorrenteAte);

public sealed record FeriadoDto(long Id, string Data, string Nome);
public sealed record NovoFeriado(string Data, string Nome);
public sealed record ImportacaoFeriados(int Ano);

/// <summary>Como fica um dia do profissional: os turnos que valem (grade ou exceção) e o que sobra
/// depois de feriado e bloqueios.</summary>
public sealed record DisponibilidadeDoDia(string Data, bool Feriado, string? NomeFeriado, bool Excecao,
    IReadOnlyList<Horario> Turnos, IReadOnlyList<Horario> Livre);
