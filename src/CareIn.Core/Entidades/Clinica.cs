namespace CareIn.Core.Entidades;

/// <summary>O tenant. A clínica só enxerga a si mesma (filtro por `Id`).</summary>
public class Clinica
{
    public const string FusoPadrao = "America/Fortaleza"; // Natal: UTC-3, sem horário de verão

    public long Id { get; set; }
    public string Nome { get; set; } = null!;

    /// <summary>Identificador público, usado no portal `/agendar/&lt;slug&gt;`. Único, minúsculo.</summary>
    public string Slug { get; set; } = null!;

    /// <summary>Fuso IANA da clínica. Todo horário mostrado ou agendado é convertido por ele; o
    /// banco guarda sempre UTC (timestamptz).</summary>
    public string FusoHorario { get; set; } = FusoPadrao;

    public bool Ativa { get; set; } = true;
    public DateTime CriadoEm { get; set; }
}
