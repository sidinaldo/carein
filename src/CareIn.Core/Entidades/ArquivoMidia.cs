namespace CareIn.Core.Entidades;

/// <summary>===================== O ANEXO QUE O PACIENTE MANDOU =====================
///
/// Decisão do Muse (bloco 3): o download é ASSÍNCRONO (o webhook só anota, o `BaixadorMidias`
/// baixa), o arquivo vai para o ARMAZENAMENTO PRIVADO DA CLÍNICA, o download pela API é só
/// autenticado e isolado por clínica, com LIMITE de tamanho e de tipo, e RETENÇÃO CURTA registrada
/// aqui (`ExpiraEm`, `ApagadaEm`). NUNCA URL PÚBLICA: o arquivo não fica em pasta servida, e o nome
/// no disco é sorteado, sem o nome original nem a extensão.
///
/// Uma linha por mensagem com anexo (`uq_midias_mensagem`).
/// ==========================================================================</summary>
public class ArquivoMidia : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long MensagemId { get; set; }
    public EstadoMidia Estado { get; set; } = EstadoMidia.Pendente;
    /// <summary>O tipo conferido NO ARQUIVO baixado (não o anunciado).</summary>
    public string? Mime { get; set; }
    public long? TamanhoBytes { get; set; }
    /// <summary>SHA-256 do conteúdo, em hexadecimal: prova de integridade para a auditoria.</summary>
    public string? Sha256 { get; set; }
    /// <summary>Onde está no armazenamento privado (`{clinica}/{aaaa}/{mm}/{sorteado}`). Nunca vai à tela.</summary>
    public string? Chave { get; set; }
    public int Tentativas { get; set; }
    public DateTime? ProximaTentativaEm { get; set; }
    /// <summary>Por que foi recusada ou falhou — sem o conteúdo.</summary>
    public string? Erro { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime? BaixadaEm { get; set; }
    /// <summary>A retenção: até quando o arquivo fica. Passou, o arquivo sai do disco.</summary>
    public DateTime? ExpiraEm { get; set; }
    public DateTime? ApagadaEm { get; set; }
}
