namespace CareIn.Core.Servicos;

// ===================== LGPD MÍNIMA (FASE 4, BLOCO 4) =====================

/// <summary>O operador publica uma versão nova (rota de administração). O texto é dele.</summary>
public sealed record NovoDocumentoLegal(string? Tipo, string? Versao, string? Titulo, string? Conteudo);

public sealed record DocumentoLegalDto(long Id, string Tipo, string Versao, string Titulo, string Conteudo, string PublicadoEm);

/// <summary>Uma versão publicada, para o operador: `Faltam` = pessoas que usam o CareIn e ainda não aceitaram
/// (só na versão vigente; o registro de operações é para consulta, ninguém aceita).</summary>
public sealed record DocumentoPublicado(long Id, string Tipo, string Versao, string Titulo, string PublicadoEm, bool Vigente,
    bool PedeAceite, int Aceites, int Faltam);

/// <summary>O que falta a pessoa aceitar para usar o sistema. Vazio = nada.</summary>
public sealed record PendenciasLegais(IReadOnlyList<DocumentoLegalDto> Pendentes);

public sealed record AceiteDeDocumentos(IReadOnlyList<long>? DocumentoIds);

public sealed record AceiteLegalDto(string Usuario, string Papel, string Tipo, string Versao, string AceitoEm);

public sealed record ConsentimentoDto(string Acao, string? Motivo, string? Usuario, string Quando);

public sealed record SolicitacaoTitularDto(long Id, long? PacienteId, string Nome, string? Contato, string Tipo, string Estado,
    string? Detalhe, string? Resposta, string RecebidaEm, string PrazoEm, bool Vencida, string? ConcluidaEm);

/// <summary>`Canal` guia o contato: "whatsapp" (telefone com DDD) ou "email". Sem canal, o contato vale
/// como veio (texto livre, compatível com quem já chamava assim).</summary>
public sealed record NovaSolicitacaoTitular(long? PacienteId, string? Nome, string? Contato, string? Tipo, string? Detalhe, string? Canal = null);

/// <summary>Até quando responder um pedido registrado agora, já no fuso da clínica ("aaaa-mm-dd hh:mm").</summary>
public sealed record PrazoSolicitacaoDto(int Dias, string ResponderAte);

public sealed record ConclusaoSolicitacao(bool Atendida, string? Resposta);

/// <summary>A privacidade de um paciente, para a recepção: o consentimento para mensagem (estado e
/// histórico) e os pedidos dele. `AutorizacaoLembrete`: autorizado, sem_autorizacao ou recusado. `Origem`: de
/// qual importação o cadastro veio. `PodeAnonimizar` e o motivo vêm decididos do servidor.</summary>
public sealed record PrivacidadePaciente(bool NaoQuerMensagem, IReadOnlyList<ConsentimentoDto> Historico,
    IReadOnlyList<SolicitacaoTitularDto> Solicitacoes, bool PodeAnonimizar, string? MotivoNaoAnonimiza,
    string AutorizacaoLembrete = "autorizado", string? Origem = null);

/// <summary>Como o paciente autorizou ("no balcão", "por telefone"). Fica no histórico.</summary>
public sealed record NovaAutorizacaoLembrete(string? Como);

public sealed record EncarregadoDto(string? Nome, string? Contato);

// ----- exportação (direito de acesso): o que a clínica guarda do paciente, em JSON
public sealed record ExportacaoPaciente(string GeradaEm, string Clinica, ExportCadastro Cadastro, IReadOnlyList<ExportConsulta> Consultas,
    IReadOnlyList<ConsentimentoDto> Consentimentos, IReadOnlyList<ExportListaEspera> ListaDeEspera,
    IReadOnlyList<ExportMensagem> Mensagens, IReadOnlyList<SolicitacaoTitularDto> Solicitacoes);
public sealed record ExportCadastro(string Nome, string? Telefone, string? Email, string? DataNascimento, string? Cpf, string? Observacao, string CriadoEm, string? Origem = null);
public sealed record ExportConsulta(string Inicio, string Profissional, string? Tipo, string Estado, string Canal);
public sealed record ExportListaEspera(string Estado, string CriadoEm);
public sealed record ExportMensagem(string Quando, string Direcao, string? Texto, string? Midia);
