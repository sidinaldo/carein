namespace CareIn.Core.Servicos;

// ===================== SALA DE ESPERA (FASE 4, BLOCO 1) =====================

/// <summary>`EncerraAntes`: o profissional ainda está com outro paciente (nome curto). Chamar continua
/// valendo; ao lado aparece "Encerrar e chamar", que encerra esse e chama este de uma vez.
/// Uma consulta de hoje vista da recepção. Horas locais "HH:mm". `AtrasoMinutos` (a chegar:
/// quanto passou do horário sem chegar) e `EsperaMinutos` (na sala: desde a chegada) vêm prontos do
/// servidor, como as permissões de cada botão.</summary>
public sealed record ItemSalaDeEspera(long ConsultaId, string Inicio, string Fim, long ProfissionalId, string Profissional,
    string Cor, long PacienteId, string Paciente, string Estado, string? ChegouEm, string? ChamadoEm,
    int? AtrasoMinutos, int? EsperaMinutos, bool PodeCheckIn, bool PodeDesfazerCheckIn, bool PodeChamar, bool PodeFinalizar,
    string? Sala = null, string? EncerraAntes = null);

/// <summary>A sala de hoje, em três filas: a chegar, na sala, em atendimento. Atendidas e faltas
/// só como contagem.</summary>
public sealed record SalaDeEsperaDto(string Data, string Agora, IReadOnlyList<ItemSalaDeEspera> AChegar,
    IReadOnlyList<ItemSalaDeEspera> NaSala, IReadOnlyList<ItemSalaDeEspera> EmAtendimento, int Atendidas, int Faltas,
    IReadOnlyList<ItemSalaDeEsperaEsquecido>? Esquecidos = null);

/// <summary>Atendimento de dia anterior que ficou aberto (chegou ou foi chamado e ninguém encerrou).
/// Nada se encerra sozinho: a recepção vê e encerra.</summary>
public sealed record ItemSalaDeEsperaEsquecido(long ConsultaId, string Data, string Inicio, string Profissional, string Paciente,
    string Estado, bool PodeFinalizar);
