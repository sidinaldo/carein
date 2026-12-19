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

public sealed record TipoConsultaDto(long Id, string Nome, int DuracaoMinutos, decimal? PrecoReferencia, bool Ativo);
public sealed record NovoTipoConsulta(string Nome, int DuracaoMinutos, decimal? PrecoReferencia);
public sealed record AlteracaoTipoConsulta(string Nome, int DuracaoMinutos, decimal? PrecoReferencia, bool Ativo);
