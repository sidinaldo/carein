namespace CareIn.Core.Servicos;

// ===================== CADASTROS DO NÚCLEO CLÍNICO (FASE 2, BLOCO 2) =====================
// Um DTO por endpoint: a entidade nunca sai pela API.

public sealed record EspecialidadeDto(long Id, string Nome, bool Ativa);
public sealed record NovaEspecialidade(string Nome);
public sealed record AlteracaoEspecialidade(string Nome, bool Ativa);

public sealed record EspecialidadeDoProfissional(long Id, string Nome);

/// <summary>Linha da lista e da ficha. `UsuarioNome` só para mostrar a quem o login pertence.</summary>
public sealed record ProfissionalDto(long Id, string Nome, string? Registro, int DuracaoPadraoMinutos,
    string Cor, bool Ativo, long? UsuarioId, string? UsuarioNome,
    IReadOnlyList<EspecialidadeDoProfissional> Especialidades, string? Sala = null);

/// <summary>`Cor` nula = a próxima da paleta. `UsuarioId` nulo = profissional sem login.</summary>
public sealed record NovoProfissional(string Nome, string? Registro, int? DuracaoPadraoMinutos, string? Cor,
    IReadOnlyList<long>? EspecialidadeIds, long? UsuarioId, string? Sala = null);

public sealed record AlteracaoProfissional(string Nome, string? Registro, int DuracaoPadraoMinutos, string Cor,
    IReadOnlyList<long>? EspecialidadeIds, long? UsuarioId, bool Ativo, string? Sala = null);

/// <summary>O que o formulário de profissional oferece (Muse, 19/12): a paleta fechada de cores, as
/// durações comuns e as salas já usadas na clínica (profissionais e grade), para o nome sair igual na TV.</summary>
public sealed record OpcoesProfissionalDto(IReadOnlyList<string> Cores, IReadOnlyList<int> Duracoes, IReadOnlyList<string> Salas);

/// <summary>Desativar pela linha da lista: o motivo ("saiu", "afastado" ou "outro") vai para a trilha.</summary>
public sealed record DesativacaoProfissional(string? Motivo);

/// <summary>O profissional desativado e quantas consultas dele continuam marcadas daqui para a frente
/// (nada se cancela sozinho: a recepção remarca).</summary>
public sealed record ProfissionalDesativadoDto(ProfissionalDto Profissional, int ConsultasMarcadas);

public sealed record TipoConsultaDto(long Id, string Nome, int DuracaoMinutos, decimal? PrecoReferencia, bool Ativo);
public sealed record NovoTipoConsulta(string Nome, int DuracaoMinutos, decimal? PrecoReferencia);
public sealed record AlteracaoTipoConsulta(string Nome, int DuracaoMinutos, decimal? PrecoReferencia, bool Ativo);
