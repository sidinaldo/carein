namespace CareIn.Core.Entidades;

/// <summary>O link para quem esqueceu a senha, gerado pelo dono (para a equipe) ou pelo operador CareIn (só para um dono). Vale uma vez e por pouco
/// tempo. O banco guarda só o hash do token; a senha de antes continua valendo até o link ser usado.
/// A linha fica depois de usada: é ela que conta no histórico quem gerou e quando foi usado.</summary>
public class LinkNovaSenha : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    /// <summary>De quem é a senha.</summary>
    public long UsuarioId { get; set; }
    /// <summary>SHA-256 (hex) do token.</summary>
    public string TokenHash { get; set; } = null!;

    /// <summary>Quem da clínica gerou. Nulo = o operador CareIn, que não é usuário de clínica.</summary>
    public long? CriadoPor { get; set; }
    public DateTime CriadoEm { get; set; }
    public string? CriadoIp { get; set; }
    public string? CriadoNavegador { get; set; }
    public DateTime ExpiraEm { get; set; }

    public DateTime? UsadoEm { get; set; }
    public string? UsadoIp { get; set; }
    public string? UsadoNavegador { get; set; }
    /// <summary>Trocado por um link novo, ou a senha/o acesso da pessoa mudou antes do uso.</summary>
    public DateTime? CanceladoEm { get; set; }
}
