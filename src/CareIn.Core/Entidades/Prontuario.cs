namespace CareIn.Core.Entidades;

// ===================== PRONTUÁRIO SIMPLES (FASE 4, BLOCO 3) =====================
// Retenção de 20 anos: NADA daqui se apaga (só o rascunho que nunca foi assinado). As chaves
// estrangeiras são RESTRICT, e triggers no banco recusam UPDATE de registro assinado e DELETE de
// registro assinado, adendo e documento — o banco tem a última palavra, não só o serviço.

/// <summary>A chave de dados de uma clínica, EMBRULHADA pela chave mestra (ver `CifraProntuario`).
/// Uma linha por versão; a mais alta cifra o que é escrito agora.</summary>
public class ChaveProntuario : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public int Versao { get; set; }
    public string ChaveEmbrulhada { get; set; } = null!;
    public DateTime CriadaEm { get; set; }
}

public enum TipoCampoAnamnese { Texto, TextoLongo, SimNao }

/// <summary>O modelo de anamnese de uma especialidade (ou geral, sem especialidade), editável pela
/// clínica. O registro GUARDA UMA CÓPIA dos campos: mudar o modelo não muda o que já foi escrito.
/// Os campos não são dado clínico (são as perguntas): ficam em claro, em JSON.</summary>
public class ModeloAnamnese : IPertenceAClinica
{
    public const int MaxCampos = 40;
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string Nome { get; set; } = null!;
    public long? EspecialidadeId { get; set; }
    public string CamposJson { get; set; } = "[]";
    public bool Ativo { get; set; } = true;
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

public enum TipoRegistroClinico { Anamnese, Evolucao, Adendo }
public enum EstadoRegistroClinico { Rascunho, Assinado }

/// <summary>Anamnese, evolução ou adendo de um paciente. `Conteudo` é CIFRADO (texto da evolução, ou o
/// JSON da anamnese com a cópia dos campos). Nasce rascunho, que só o autor edita; ASSINADO não muda
/// nunca mais — corrigir é adendo, que já nasce assinado e aponta para o original.
///
/// `HashAssinatura`: SHA-256 de paciente, tipo, autor, horário e o texto EXATO assinado. A leitura
/// confere: se o conteúdo decifrado não bater com o selo, a tela mostra o alerta.</summary>
public class RegistroClinico : IPertenceAClinica
{
    public const int MaxTexto = 20_000;
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long PacienteId { get; set; }
    public long? ConsultaId { get; set; }
    public TipoRegistroClinico Tipo { get; set; }
    public long? RegistroOrigemId { get; set; }
    public EstadoRegistroClinico Estado { get; set; }
    public long AutorId { get; set; }
    public long ProfissionalId { get; set; }
    public string Conteudo { get; set; } = null!;
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
    public DateTime? AssinadoEm { get; set; }
    public string? HashAssinatura { get; set; }
}

public enum TipoDocumentoClinico { Exame, Atestado, Receita, Outro }

/// <summary>Arquivo do prontuário (exame, atestado). No disco, CIFRADO e com nome sorteado pelo
/// servidor; o download é sempre autenticado e registrado. Não se apaga.</summary>
public class DocumentoClinico : IPertenceAClinica
{
    public const int MaxDescricao = 200;
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long PacienteId { get; set; }
    public TipoDocumentoClinico Tipo { get; set; }
    public string Descricao { get; set; } = null!;
    public string TipoConteudo { get; set; } = null!;
    public long Tamanho { get; set; }
    public string ArquivoChave { get; set; } = null!;
    public int ChaveVersao { get; set; }
    public string HashConteudo { get; set; } = null!;
    public long EnviadoPor { get; set; }
    public long ProfissionalId { get; set; }
    public DateTime EnviadoEm { get; set; }
}

public static class TextosProntuario
{
    public static readonly MapaDeTexto<TipoRegistroClinico> TipoRegistro = new(
        (TipoRegistroClinico.Anamnese, "anamnese"), (TipoRegistroClinico.Evolucao, "evolucao"), (TipoRegistroClinico.Adendo, "adendo"));

    public static readonly MapaDeTexto<EstadoRegistroClinico> Estado = new(
        (EstadoRegistroClinico.Rascunho, "rascunho"), (EstadoRegistroClinico.Assinado, "assinado"));

    public static readonly MapaDeTexto<TipoDocumentoClinico> TipoDocumento = new(
        (TipoDocumentoClinico.Exame, "exame"), (TipoDocumentoClinico.Atestado, "atestado"),
        (TipoDocumentoClinico.Receita, "receita"), (TipoDocumentoClinico.Outro, "outro"));

    public static readonly MapaDeTexto<TipoCampoAnamnese> TipoCampo = new(
        (TipoCampoAnamnese.Texto, "texto"), (TipoCampoAnamnese.TextoLongo, "texto_longo"), (TipoCampoAnamnese.SimNao, "sim_nao"));
}
