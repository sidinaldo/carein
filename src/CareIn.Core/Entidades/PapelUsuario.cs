namespace CareIn.Core.Entidades;

/// <summary>Os papéis da Fase 0. No banco vão como texto minúsculo (`dono`, `medico`,
/// `recepcionista`), com CHECK — ver <see cref="Papeis"/>.</summary>
public enum PapelUsuario
{
    /// <summary>Dono/administrador da clínica: equipe, configuração e trilha.</summary>
    Dono,
    Medico,
    Recepcionista
}

/// <summary>O texto do papel, num lugar só: o banco, o token e as políticas de rota leem daqui.</summary>
public static class Papeis
{
    public const string Dono = "dono";
    public const string Medico = "medico";
    public const string Recepcionista = "recepcionista";

    public static string Texto(PapelUsuario papel) => papel switch
    {
        PapelUsuario.Dono => Dono,
        PapelUsuario.Medico => Medico,
        PapelUsuario.Recepcionista => Recepcionista,
        _ => throw new ArgumentOutOfRangeException(nameof(papel))
    };

    public static PapelUsuario? DoTexto(string? texto) => texto switch
    {
        Dono => PapelUsuario.Dono,
        Medico => PapelUsuario.Medico,
        Recepcionista => PapelUsuario.Recepcionista,
        _ => null
    };

    public static readonly IReadOnlyList<string> Todos = [Dono, Medico, Recepcionista];
}
