using CareIn.Core.Entidades;

namespace CareIn.Core.Servicos;

// DTO por endpoint: entidade nunca vaza para a API.

public sealed record PedidoLogin(string Email, string Senha);

/// <summary>De onde veio o login: o IP, o navegador em texto ("Chrome no Windows") e por quanto tempo
/// o token vai valer.</summary>
public sealed record OrigemDoAcesso(string? Ip, string? Navegador, TimeSpan Validade);

public sealed record TrocaDeSenha(string SenhaAtual, string NovaSenha);

/// <summary>Uma linha do histórico de acessos. `Situacao`: aberta, outro_login, saiu, senha_trocada,
/// acesso_alterado, expirou (entradas) ou senha_errada, bloqueado, desativado (tentativas que não
/// entraram), ou link_gerado, link_usado (nova senha pelo dono).
/// `Texto` é a frase pronta. `EstaSessao` = é a de quem está olhando.</summary>
public sealed record AcessoDto(string Id, long UsuarioId, string Pessoa, DateTime Quando, string? Navegador, string? Ip,
    string Situacao, string Texto, DateTime? FimEm, bool EstaSessao);

public sealed record PessoaDoHistorico(long Id, string Nome);
public sealed record HistoricoDeAcessos(IReadOnlyList<AcessoDto> Acessos, bool TemMais, IReadOnlyList<PessoaDoHistorico> Pessoas);

/// <summary>`WhatsappOficialLiberado`: a clínica ENXERGA o estado, mas não o muda (só o operador).</summary>
public sealed record ClinicaResumo(long Id, string Nome, string Slug, string FusoHorario, bool WhatsappOficialLiberado);

public sealed record UsuarioLogado(long Id, string Nome, string Email, string Papel, ClinicaResumo Clinica,
    IReadOnlyList<string>? Permissoes = null);

/// <summary>O que o serviço de autenticação devolve para a Api emitir o token.</summary>
public sealed record UsuarioAutenticado(
    long Id, long ClinicaId, string Nome, string Email, PapelUsuario Papel, int VersaoSessao, ClinicaResumo Clinica,
    IReadOnlyList<string>? Permissoes = null);

public enum ResultadoLogin { Ok, CredenciaisInvalidas, Bloqueado }

public sealed record RespostaLogin(ResultadoLogin Resultado, UsuarioAutenticado? Usuario = null);

/// <summary>`Situacao`: ativo, inativo, convite_pendente ou convite_expirado. E-mail, último
/// acesso e validade do convite só vão para quem gerencia a equipe; para os demais saem nulos.</summary>
public sealed record MembroEquipe(long Id, string Nome, string? Email, string Papel, bool Ativo, DateTime? UltimoAcessoEm,
    string Situacao = "ativo", DateTime? ConviteExpiraEm = null);

/// <summary>Um papel e os gestos que ele tem por padrão (nomes da API).</summary>
public sealed record PapelExplicado(string Papel, IReadOnlyList<string> Pode);

public sealed record NovoConvite(string Nome, string Email, string Papel);

/// <summary>O token em claro sai SÓ AQUI, uma vez: o dono entrega o link à pessoa (o CareIn ainda
/// não manda e-mail). O banco guarda só o hash.</summary>
public sealed record ConviteGerado(long UsuarioId, string Token, DateTime ExpiraEm);

/// <summary>O token em claro sai SÓ AQUI, uma vez, para o dono entregar o link.</summary>
public sealed record LinkNovaSenhaGerado(long UsuarioId, string Token, DateTime ExpiraEm);
public sealed record NovaSenhaParaCriar(string Nome, string Email, string Clinica);

public sealed record ConviteParaAceitar(string Nome, string Email, string Clinica, string Papel);
public sealed record AceiteConvite(string Senha);

public sealed record AlteracaoAtivo(bool Ativo);

/// <summary>`Concedida` nulo = tira a exceção (volta a valer o papel).</summary>
public sealed record AlteracaoPermissao(string Permissao, bool? Concedida);

/// <summary>Um gesto delegável, para a tela de permissões da pessoa.</summary>
public sealed record GestoDaPessoa(string Permissao, bool DoPapel, bool Efetiva, bool? Excecao);
public sealed record PermissoesDoMembro(long UsuarioId, string Papel, bool Editavel, IReadOnlyList<GestoDaPessoa> Gestos);

public sealed record DadosClinica(long Id, string Nome, string Slug, string FusoHorario,
    string? Telefone, string? EmailContato, string? Endereco, int AntecedenciaMinimaMinutos,
    bool PortalAtivo = false, bool PortalExigeAprovacao = false, int PortalDiasAFrente = 30, bool TravaChamada = false,
    string? TipoNome = null);
/// <summary>Campo nulo = mantém o atual (antecedência, as chaves do portal e a trava da chamada).</summary>
public sealed record AlteracaoClinica(string Nome, string FusoHorario, string? Telefone, string? EmailContato, string? Endereco,
    int? AntecedenciaMinimaMinutos = null, bool? PortalAtivo = null, bool? PortalExigeAprovacao = null, int? PortalDiasAFrente = null,
    bool? TravaChamada = null);

/// <summary>`Nome` é o passo em poucas palavras. `Opcional` não segura a conclusão (nem toda clínica tem recepção).
/// `Pendencia`: começou e falta algo que não pode ficar esquecido, mesmo no opcional.</summary>
public sealed record PassoOnboarding(string Codigo, string Titulo, bool Feito, string Nome = "", bool Opcional = false,
    string? Pendencia = null);
public sealed record OnboardingDto(IReadOnlyList<PassoOnboarding> Passos, bool Concluido);

public sealed record NovoMembro(string Nome, string Email, string Papel, string SenhaInicial);

public sealed record NovoPapel(string Papel);

/// <summary>Sem `SenhaDono`, o dono nasce com convite pendente e o link sai uma vez só em `ClinicaCriada`
/// (Fase 4, bloco 6): o operador não precisa escolher a senha de ninguém.
///
/// Com `Tipo`, a clínica já nasce com as especialidades e os tipos de consulta do modelo; `Areas` só vale na
/// multiprofissional. Sem `Tipo`, nasce vazia.</summary>
public sealed record NovaClinica(string Nome, string Slug, string? FusoHorario, string NomeDono, string EmailDono, string? SenhaDono = null,
    string? Tipo = null, IReadOnlyList<string>? Areas = null);

public sealed record ClinicaCriada(long ClinicaId, string Slug, long DonoId, string? ConviteToken = null, DateTime? ConviteExpiraEm = null);

/// <summary>O operador liga ou desliga o WhatsApp oficial de uma clínica.</summary>
public sealed record AlteracaoWhatsappOficial(bool Liberado);

public sealed record WhatsappOficialDaClinica(long ClinicaId, bool Liberado);

/// <summary>O operador muda o teto de números de WhatsApp de uma clínica. `VoltarAoPlano` apaga o ajuste e
/// a clínica volta a seguir o plano; sem ele, `Limite` e `Motivo` são obrigatórios (o motivo fica na trilha).</summary>
public sealed record AlteracaoLimiteConexoes(int? Limite = null, bool VoltarAoPlano = false, string? Motivo = null);

/// <summary>O teto que vale agora; `DoPlano` = vem do plano, sem ajuste próprio da clínica.</summary>
public sealed record LimiteConexoesDaClinica(long ClinicaId, int Limite, int EmUso, bool DoPlano);

public sealed record EventoTrilha(long Id, long? UsuarioId, string Acao, string? Alvo, string? Ip, DateTime Quando);
