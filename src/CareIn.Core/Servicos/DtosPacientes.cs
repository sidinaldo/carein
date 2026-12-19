namespace CareIn.Core.Servicos;

// ===================== PACIENTES (FASE 2, BLOCO 6) =====================
// Só cadastro: nada clínico (Fase 4). Telefone sai formatado; CPF sai formatado.

/// <summary>Uma linha da busca rápida da recepção. Com contexto (Muse, 19/12): a próxima consulta
/// (hora local "aaaa-mm-ddTHH:mm" e quem atende), quantas faltas o paciente tem e se ele vem HOJE.</summary>
public sealed record PacienteResumo(long Id, string Nome, string? Telefone, string? DataNascimento, bool Ativo,
    string? Proxima = null, string? ProximaProfissional = null, int Faltas = 0, bool Hoje = false);

public sealed record PacienteDto(long Id, string Nome, string? Telefone, string? Email, string? DataNascimento, string? Cpf,
    string? Observacao, bool Ativo, string CriadoEm);

/// <summary>Uma consulta na ficha do paciente (as futuras e as últimas).</summary>
public sealed record ConsultaDoPaciente(long Id, string Inicio, string ProfissionalNome, string Estado, bool Encaixe);

/// <summary>A ficha: o cadastro, as consultas e — para quem atende conversas — as conversas do
/// WhatsApp com o mesmo telefone.</summary>
public sealed record PacienteDetalhe(PacienteDto Paciente, IReadOnlyList<ConsultaDoPaciente> Consultas,
    IReadOnlyList<ConversaDoPaciente>? Conversas);

public sealed record ConversaDoPaciente(long Id, string ConexaoNome, DateTime UltimaMensagemEm);

/// <summary>Cadastro e edição. `DataNascimento` em AAAA-MM-DD. `Ativo` só na edição (nulo = mantém).</summary>
public sealed record DadosPaciente(string Nome, string? Telefone, string? Email, string? DataNascimento, string? Cpf,
    string? Observacao, bool? Ativo = null);
