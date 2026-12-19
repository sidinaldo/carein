namespace CareIn.Core.Servicos;

// ===================== GRADE, EXCEÇÕES, BLOQUEIOS E FERIADOS (FASE 2, BLOCO 3) =====================
// Toda hora que entra e sai daqui é HORA LOCAL DA CLÍNICA, em texto: "08:30", "2027-03-01",
// "2027-03-01T14:00". O banco guarda instante; a conversão é do servidor, nunca da tela.

/// <summary>`EspecialidadeId` nulo = o turno vale para todas as especialidades do profissional.
/// `Sala` nula = a sala do profissional.</summary>
public sealed record TurnoSemanal(int DiaSemana, string Inicio, string Fim, long? EspecialidadeId = null, string? Sala = null);
/// <summary>`ConsultasAfetadas` só vem na resposta de uma alteração: o que ficou fora do horário.</summary>
public sealed record GradeDto(long ProfissionalId, IReadOnlyList<TurnoSemanal> Turnos,
    IReadOnlyList<ConsultaAfetada>? ConsultasAfetadas = null);
public sealed record AlteracaoGrade(IReadOnlyList<TurnoSemanal>? Turnos);

public sealed record Horario(string Inicio, string Fim);
public sealed record ExcecaoDto(string Data, string? Motivo, IReadOnlyList<Horario> Turnos,
    IReadOnlyList<ConsultaAfetada>? ConsultasAfetadas = null);
/// <summary>`Turnos` vazio ou nulo = o profissional não atende no dia.</summary>
public sealed record DefinicaoExcecao(string? Motivo, IReadOnlyList<Horario>? Turnos);

public sealed record BloqueioDto(long Id, long? ProfissionalId, string? ProfissionalNome, string Tipo,
    string Inicio, string Fim, string? Motivo, string Recorrencia, string? RecorrenteAte,
    IReadOnlyList<ConsultaAfetada>? ConsultasAfetadas = null);
/// <summary>`ProfissionalId` nulo = a clínica inteira. `Recorrencia`: nenhuma (padrão), semanal ou anual.</summary>
public sealed record NovoBloqueio(long? ProfissionalId, string Tipo, string Inicio, string Fim, string? Motivo,
    string? Recorrencia, string? RecorrenteAte);

public sealed record FeriadoDto(long Id, string Data, string Nome, IReadOnlyList<ConsultaAfetada>? ConsultasAfetadas = null);
public sealed record NovoFeriado(string Data, string Nome);
public sealed record ImportacaoFeriados(int Ano);

/// <summary>Como fica um dia do profissional: os turnos que valem (grade ou exceção) e o que sobra
/// depois de feriado e bloqueios.</summary>
public sealed record DisponibilidadeDoDia(string Data, bool Feriado, string? NomeFeriado, bool Excecao,
    IReadOnlyList<Horario> Turnos, IReadOnlyList<Horario> Livre);

/// <summary>Quem atende hoje. `Situacao`: atende, folga, feriado ou bloqueado (turno todo bloqueado).</summary>
public sealed record ProfissionalHojeDto(long Id, string Nome, string Cor, string Situacao, bool Excecao, string? Feriado,
    IReadOnlyList<Horario> Turnos, IReadOnlyList<Horario> Livre, string? Sala);
public sealed record QuemAtendeHojeDto(string Data, IReadOnlyList<ProfissionalHojeDto> Profissionais);

// ===================== MOTOR DE SLOTS (FASE 2, BLOCO 4) =====================
public sealed record HorariosDoDia(string Data, IReadOnlyList<Horario> Horarios);
/// <summary>Os horários livres de um profissional num intervalo de dias, já na duração pedida.</summary>
public sealed record OfertaDeHorarios(long ProfissionalId, int DuracaoMinutos, int AntecedenciaMinimaMinutos,
    IReadOnlyList<HorariosDoDia> Dias);

public sealed record ConflitoDto(string Motivo, string Descricao, Horario? Com);
/// <summary>A conferência de um horário pedido: `Livre` = cabe sem encaixe; senão, os conflitos para a
/// recepção decidir (forçar é gesto próprio, e fica na trilha).</summary>
public sealed record ConferenciaDeHorario(bool Livre, IReadOnlyList<ConflitoDto> Conflitos);
