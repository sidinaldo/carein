namespace CareIn.Core.Entidades;

/// <summary>===================== A EXCEÇÃO DE PERMISSÃO DE UMA PESSOA =====================
///
/// O papel dá a base (`Permissoes`); esta linha liga (`Concedida = true`) ou desliga um gesto
/// DELEGÁVEL para uma pessoa só. Sem linha, vale o papel. O dono não tem exceção, e gesto
/// indelegável é ignorado no cálculo mesmo que a linha exista (ver `Permissoes.Pode`).
///
/// `Permissao` é o nome da API (`agendar`), legível no banco, com CHECK.
/// ======================================================================</summary>
public class UsuarioPermissao : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long UsuarioId { get; set; }
    public string Permissao { get; set; } = null!;
    public bool Concedida { get; set; }
    public DateTime CriadoEm { get; set; }
    public long? CriadoPor { get; set; }
}
