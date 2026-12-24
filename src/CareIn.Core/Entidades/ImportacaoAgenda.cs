namespace CareIn.Core.Entidades;

/// <summary>===================== UMA IMPORTAÇÃO DA AGENDA JÁ MARCADA =====================
/// As consultas que a clínica já tinha marcado antes do CareIn, trazidas de uma vez. Cada consulta e cada
/// paciente criado apontam para cá: é o que permite desfazer.
///
/// ⚠️ Os lembretes destas consultas ficam PARADOS até o dono conferir a agenda (`LiberadaEm`). Uma planilha
/// com a coluna de data trocada não pode virar cem mensagens erradas.
/// ===============================================================================</summary>
public class ImportacaoAgenda : IPertenceAClinica
{
    public const int MaxFonte = 120;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    /// <summary>O nome do arquivo ou "Lista colada".</summary>
    public string Fonte { get; set; } = null!;
    public int Consultas { get; set; }
    public int Pacientes { get; set; }
    public long CriadoPor { get; set; }
    public DateTime CriadoEm { get; set; }

    /// <summary>Quando o dono conferiu a agenda e liberou os lembretes. Nulo = parados.</summary>
    public DateTime? LiberadaEm { get; set; }
    public long? LiberadaPor { get; set; }

    public DateTime? DesfeitaEm { get; set; }
    public long? DesfeitaPor { get; set; }
    /// <summary>Quantas consultas saíram ao desfazer. As outras ficaram porque já estavam em uso.</summary>
    public int? Apagadas { get; set; }

    /// <summary>O motivo gravado no lembrete enquanto o dono não confere.</summary>
    public const string LembreteParado = "Parado até o dono conferir a agenda importada.";
}
