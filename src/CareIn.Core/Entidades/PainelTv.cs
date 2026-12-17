namespace CareIn.Core.Entidades;

/// <summary>===================== O PAINEL DE TV DA SALA DE ESPERA =====================
///
/// Uma TV (ou um navegador num monitor) que mostra quem foi chamado. Entra SEM login, por um token
/// próprio da clínica — nunca o slug público do portal: quem conhece o portal não vê a sala. O token
/// só aparece uma vez, na criação; no banco fica o SHA-256. Revogar desliga na próxima leitura.
/// A TV só recebe primeiro nome + inicial do sobrenome e o profissional: nada de telefone, nome
/// completo ou motivo.
/// ======================================================================</summary>
public class PainelTv : IPertenceAClinica
{
    public const int MaxNome = 60;
    public const int MaxAtivosPorClinica = 5;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string Nome { get; set; } = null!;
    public string TokenHash { get; set; } = null!;
    public DateTime CriadoEm { get; set; }
    public long? CriadoPor { get; set; }
    public DateTime? RevogadoEm { get; set; }
    public DateTime? UltimoAcessoEm { get; set; }
}
