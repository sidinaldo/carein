namespace CareIn.Core.Entidades;

/// <summary>===================== O PAINEL DE TV DA SALA DE ESPERA =====================
///
/// Uma TV (ou um navegador num monitor) que mostra quem foi chamado. Entra SEM login, por um token
/// próprio da clínica — nunca o slug público do portal: quem conhece o portal não vê a sala. No
/// banco ficam o SHA-256 (é por ele que a TV entra) e o token CIFRADO (`CifraSegredos`), só para a
/// equipe achar o endereço de novo quando for ligar a TV. Revogar desliga e apaga o cifrado.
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
    /// <summary>Nulo em painel revogado e em painel de antes desta coluna (preenche quando a TV abrir).</summary>
    public string? TokenCifrado { get; set; }
    public DateTime CriadoEm { get; set; }
    public long? CriadoPor { get; set; }
    public DateTime? RevogadoEm { get; set; }
    public DateTime? UltimoAcessoEm { get; set; }
}
