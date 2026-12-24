namespace CareIn.Core.Entidades;

/// <summary>O tipo da clínica, que decide o modelo de cadastros com que ela começa (ver
/// `ModelosDeClinica`). Veterinária fica de fora: o cadastro é do paciente pessoa, sem tutor e animal.</summary>
public enum TipoClinica
{
    ConsultorioMedico,
    Odontologia,
    Psicologia,
    Fisioterapia,
    Nutricao,
    Estetica,
    /// <summary>Junta as áreas escolhidas em `Clinica.Areas`.</summary>
    Multiprofissional,
    Outro
}

public static class TextosClinica
{
    public static readonly MapaDeTexto<TipoClinica> Tipo = new(
        (TipoClinica.ConsultorioMedico, "consultorio_medico"), (TipoClinica.Odontologia, "odontologia"),
        (TipoClinica.Psicologia, "psicologia"), (TipoClinica.Fisioterapia, "fisioterapia"),
        (TipoClinica.Nutricao, "nutricao"), (TipoClinica.Estetica, "estetica"),
        (TipoClinica.Multiprofissional, "multiprofissional"), (TipoClinica.Outro, "outro"));
}
