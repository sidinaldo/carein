namespace CareIn.Core.Servicos;

// ===================== PORTAL PÚBLICO (FASE 3, BLOCO 1) =====================
// O que sai daqui é PÚBLICO (sem login). Nada de paciente, nem de outra clínica, nem o motivo de um
// bloqueio: só o que a clínica quer mostrar para quem vai marcar. Hora em texto, hora local da clínica.

public sealed record EspecialidadePortal(long Id, string Nome);
public sealed record ProfissionalPortal(long Id, string Nome, IReadOnlyList<long> EspecialidadeIds);

public sealed record PortalDaClinica(string Nome, string? Telefone, string? Endereco, string Hoje, string Ate,
    bool ExigeAprovacao, IReadOnlyList<EspecialidadePortal> Especialidades, IReadOnlyList<ProfissionalPortal> Profissionais);

public sealed record HorarioPortal(long ProfissionalId, string Inicio);
public sealed record DiaPortal(string Data, IReadOnlyList<HorarioPortal> Horarios);
public sealed record HorariosPortal(IReadOnlyList<DiaPortal> Dias);

/// <summary>`Inicio` em "AAAA-MM-DDTHH:mm", um dos horários que o portal ofereceu.</summary>
/// <summary>`EspecialidadeId`: a escolhida no portal; o horário precisa estar num turno dela (ou de "Todas").</summary>
public sealed record PedidoPortal(long ProfissionalId, string Inicio, string Nome, string Whatsapp, long? EspecialidadeId = null);

/// <summary>A resposta é a MESMA para paciente novo ou já cadastrado: não revela cadastro.</summary>
public sealed record MarcacaoPortal(string Clinica, string Profissional, string Data, string Hora, bool AguardaAprovacao,
    string? TelefoneClinica, string? Endereco);

/// <summary>O link de remarcação (bloco 3): o token que veio no fragmento do endereço.</summary>
public sealed record TokenRemarcacao(string Token);

/// <summary>A consulta que o link remarca: só profissional, dia e hora — nada do paciente, porque o
/// link pode ter sido encaminhado.</summary>
public sealed record RemarcacaoPortal(long ProfissionalId, string Profissional, string Data, string Hora);

public sealed record PedidoRemarcacaoPortal(string Token, string Inicio);
