using CareIn.Core.Entidades;

namespace CareIn.Core.Servicos;

// DTO por endpoint: entidade nunca vaza para a API.

public sealed record PedidoLogin(string Email, string Senha);

public sealed record ClinicaResumo(long Id, string Nome, string Slug, string FusoHorario);

public sealed record UsuarioLogado(long Id, string Nome, string Email, string Papel, ClinicaResumo Clinica);

/// <summary>O que o serviço de autenticação devolve para a Api emitir o token.</summary>
public sealed record UsuarioAutenticado(
    long Id, long ClinicaId, string Nome, string Email, PapelUsuario Papel, int VersaoSessao, ClinicaResumo Clinica);

public enum ResultadoLogin { Ok, CredenciaisInvalidas, Bloqueado }

public sealed record RespostaLogin(ResultadoLogin Resultado, UsuarioAutenticado? Usuario = null);

public sealed record MembroEquipe(long Id, string Nome, string Email, string Papel, bool Ativo, DateTime? UltimoAcessoEm);

public sealed record NovoMembro(string Nome, string Email, string Papel, string SenhaInicial);

public sealed record NovoPapel(string Papel);

public sealed record NovaClinica(string Nome, string Slug, string? FusoHorario, string NomeDono, string EmailDono, string SenhaDono);

public sealed record ClinicaCriada(long ClinicaId, string Slug, long DonoId);

public sealed record EventoTrilha(long Id, long? UsuarioId, string Acao, string? Alvo, string? Ip, DateTime Quando);
