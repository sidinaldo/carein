namespace CareIn.Core.Entidades;

// ===================== LGPD MÍNIMA (FASE 4, BLOCO 4) =====================

public enum TipoDocumentoLegal { TermosDeUso, PoliticaDePrivacidade, ContratoOperador, RegistroDeOperacoes }

/// <summary>Um documento legal PUBLICADO pela SoftIO (operador), com versão. Não é de clínica: vale
/// para todas. Só recebe inclusões — a versão nova é uma linha nova; a antiga continua, para que todo
/// aceite aponte para o texto exato que a pessoa viu. O TEXTO vem do operador, nunca do código.</summary>
public class DocumentoLegal
{
    public const int MaxVersao = 20;
    public const int MaxTitulo = 120;
    public const int MaxConteudo = 200_000;

    public long Id { get; set; }
    public TipoDocumentoLegal Tipo { get; set; }
    public string Versao { get; set; } = null!;
    public string Titulo { get; set; } = null!;
    public string Conteudo { get; set; } = null!;
    public DateTime PublicadoEm { get; set; }
}

/// <summary>Quem aceitou qual versão, quando e de onde. Só recebe inclusões.</summary>
public class AceiteLegal : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long UsuarioId { get; set; }
    public long DocumentoId { get; set; }
    public DateTime AceitoEm { get; set; }
    public string? Ip { get; set; }
}

public enum AcaoConsentimento { NaoQuerMensagem, VoltouAReceber, Autorizou }

/// <summary>O histórico de consentimento para mensagem AUTOMÁTICA, por número. A lista negra diz o
/// estado de agora; esta tabela diz quem mudou, quando e por quê — e nunca se apaga.</summary>
public class ConsentimentoMensagem : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string TelefoneChave { get; set; } = null!;
    public AcaoConsentimento Acao { get; set; }
    public string? Motivo { get; set; }
    public long? UsuarioId { get; set; }
    public DateTime Quando { get; set; }
}

public enum TipoSolicitacaoTitular { Acesso, Correcao, Exclusao, Oposicao, Informacao }
public enum EstadoSolicitacaoTitular { Aberta, Atendida, Recusada }

/// <summary>Um pedido do titular (o paciente) à clínica, que é a controladora: acesso, correção,
/// exclusão, oposição a mensagens, informação. A recepção registra o que chegou por telefone, balcão ou
/// WhatsApp — não há formulário público (decisão: nada de superfície pública nova no piloto). Prazo
/// de resposta: 15 dias.</summary>
public class SolicitacaoTitular : IPertenceAClinica
{
    public const int PrazoDias = 15;
    public const int MaxTexto = 1000;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long? PacienteId { get; set; }
    public string Nome { get; set; } = null!;
    public string? Contato { get; set; }
    public TipoSolicitacaoTitular Tipo { get; set; }
    public EstadoSolicitacaoTitular Estado { get; set; } = EstadoSolicitacaoTitular.Aberta;
    public string? Detalhe { get; set; }
    public string? Resposta { get; set; }
    public DateTime RecebidaEm { get; set; }
    public DateTime PrazoEm { get; set; }
    public DateTime? ConcluidaEm { get; set; }
    public long? RegistradaPor { get; set; }
    public long? ConcluidaPor { get; set; }
}

public static class TextosLgpd
{
    public static readonly MapaDeTexto<TipoDocumentoLegal> Documento = new(
        (TipoDocumentoLegal.TermosDeUso, "termos_uso"), (TipoDocumentoLegal.PoliticaDePrivacidade, "politica_privacidade"),
        (TipoDocumentoLegal.ContratoOperador, "contrato_operador"), (TipoDocumentoLegal.RegistroDeOperacoes, "registro_operacoes"));

    public static readonly MapaDeTexto<AcaoConsentimento> Consentimento = new(
        (AcaoConsentimento.NaoQuerMensagem, "nao_quer_mensagem"), (AcaoConsentimento.VoltouAReceber, "voltou_a_receber"),
        (AcaoConsentimento.Autorizou, "autorizou"));

    public static readonly MapaDeTexto<TipoSolicitacaoTitular> TipoSolicitacao = new(
        (TipoSolicitacaoTitular.Acesso, "acesso"), (TipoSolicitacaoTitular.Correcao, "correcao"),
        (TipoSolicitacaoTitular.Exclusao, "exclusao"), (TipoSolicitacaoTitular.Oposicao, "oposicao"),
        (TipoSolicitacaoTitular.Informacao, "informacao"));

    public static readonly MapaDeTexto<EstadoSolicitacaoTitular> EstadoSolicitacao = new(
        (EstadoSolicitacaoTitular.Aberta, "aberta"), (EstadoSolicitacaoTitular.Atendida, "atendida"),
        (EstadoSolicitacaoTitular.Recusada, "recusada"));

    /// <summary>Quem aceita o quê. Todo usuário: termos e privacidade. O dono, que assina pela clínica
    /// (a controladora), também o contrato operador/controlador. O registro de operações é publicado
    /// para consulta, não para aceite.</summary>
    public static TipoDocumentoLegal[] ExigidosPara(PapelUsuario papel) => papel == PapelUsuario.Dono
        ? [TipoDocumentoLegal.TermosDeUso, TipoDocumentoLegal.PoliticaDePrivacidade, TipoDocumentoLegal.ContratoOperador]
        : [TipoDocumentoLegal.TermosDeUso, TipoDocumentoLegal.PoliticaDePrivacidade];
}
