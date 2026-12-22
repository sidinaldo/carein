namespace CareIn.Core.Servicos;

// ===================== PAINEL DE TV (FASE 4, BLOCO 2) =====================

public sealed record NovoPainelTv(string? Nome);

/// <summary>Horas locais "dd/MM HH:mm". O token não vem aqui: ver `LinkTvDto`.</summary>
public sealed record PainelTvDto(long Id, string Nome, string CriadoEm, string? UltimoAcessoEm, bool Ativo, string? RevogadoEm);

/// <summary>O painel recém-criado, com o token: vai no fragmento do endereço da TV (#t=...).</summary>
public sealed record PainelTvCriado(PainelTvDto Painel, string Token);

/// <summary>Um painel ligado e o token do endereço dele. `Token` nulo = painel antigo, de quando só o
/// hash era guardado: o endereço aparece depois que a TV dele abrir uma vez.</summary>
public sealed record LinkTvDto(long Id, string Nome, string? Token);

public sealed record TokenTv(string? Token);

/// <summary>Painel ligado: só para o servidor (não sai pela API).</summary>
public sealed record PainelTvLigado(long ClinicaId, long PainelId);

/// <summary>Uma chamada: só primeiro nome + inicial ("Maria S.") e o profissional.</summary>
/// <summary>`Sala` nula = sem sala cadastrada: a TV mostra só o profissional.</summary>
public sealed record ChamadaTv(string Chave, string Paciente, string Profissional, string Hora, string? Sala = null);

/// <summary>O que a TV mostra: a última chamada em destaque e as anteriores de hoje.</summary>
public sealed record TelaTvDto(string Clinica, string Agora, ChamadaTv? Atual, IReadOnlyList<ChamadaTv> Anteriores);
