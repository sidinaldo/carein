namespace CareIn.Core.Servicos;

// ===================== PAINEL DE TV (FASE 4, BLOCO 2) =====================

public sealed record NovoPainelTv(string? Nome);

/// <summary>Horas locais "dd/MM HH:mm". O token nunca volta depois da criação.</summary>
public sealed record PainelTvDto(long Id, string Nome, string CriadoEm, string? UltimoAcessoEm, bool Ativo, string? RevogadoEm);

/// <summary>A ÚNICA vez em que o token aparece: vai no fragmento do endereço da TV (#t=...).</summary>
public sealed record PainelTvCriado(PainelTvDto Painel, string Token);

public sealed record TokenTv(string? Token);

/// <summary>Painel ligado: só para o servidor (não sai pela API).</summary>
public sealed record PainelTvLigado(long ClinicaId, long PainelId);

/// <summary>Uma chamada: só primeiro nome + inicial ("Maria S.") e o profissional.</summary>
/// <summary>`Sala` nula = sem sala cadastrada: a TV mostra só o profissional.</summary>
public sealed record ChamadaTv(string Chave, string Paciente, string Profissional, string Hora, string? Sala = null);

/// <summary>O que a TV mostra: a última chamada em destaque e as anteriores de hoje.</summary>
public sealed record TelaTvDto(string Clinica, string Agora, ChamadaTv? Atual, IReadOnlyList<ChamadaTv> Anteriores);
