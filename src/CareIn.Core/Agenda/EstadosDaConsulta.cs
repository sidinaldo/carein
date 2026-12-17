using CareIn.Core.Entidades;

namespace CareIn.Core.Agenda;

/// <summary>===================== A MÁQUINA DE ESTADOS DA CONSULTA =====================
///
///   agendada ─┬─▶ confirmada ─┬─▶ atendida
///             │               ├─▶ faltou
///             │               ├─▶ cancelada
///             │               └─▶ remarcada
///             ├─▶ atendida / faltou / cancelada / remarcada
///
/// Cancelada, remarcada, faltou e atendida são FINAIS. Faltou e atendida só depois que a consulta
/// começou (não se dá falta no futuro). Transição inválida é erro de domínio com frase — nunca um
/// estado aceito em silêncio.
/// ======================================================================</summary>
public static class EstadosDaConsulta
{
    private static readonly Dictionary<EstadoConsulta, EstadoConsulta[]> Permitidas = new()
    {
        [EstadoConsulta.Agendada] = [EstadoConsulta.Confirmada, EstadoConsulta.Cancelada, EstadoConsulta.Remarcada,
            EstadoConsulta.Faltou, EstadoConsulta.Atendida],
        [EstadoConsulta.Confirmada] = [EstadoConsulta.Cancelada, EstadoConsulta.Remarcada,
            EstadoConsulta.Faltou, EstadoConsulta.Atendida],
        [EstadoConsulta.Cancelada] = [],
        [EstadoConsulta.Remarcada] = [],
        [EstadoConsulta.Faltou] = [],
        [EstadoConsulta.Atendida] = [],
    };

    public static bool Final(EstadoConsulta e) => Permitidas[e].Length == 0;

    /// <summary>Null = pode; senão, a frase da recusa.</summary>
    public static string? Recusa(EstadoConsulta de, EstadoConsulta para, DateTime inicioUtc, DateTime agoraUtc)
    {
        if (de == para) return $"A consulta já está {Nome(de)}.";
        if (!Permitidas[de].Contains(para))
            return Final(de)
                ? $"Consulta {Nome(de)} não muda mais de estado."
                : $"Não dá para passar de {Nome(de)} para {Nome(para)}.";
        if (para is EstadoConsulta.Faltou or EstadoConsulta.Atendida && inicioUtc > agoraUtc)
            return $"Só dá para marcar como {Nome(para)} depois que a consulta começa.";
        return null;
    }

    public static string Nome(EstadoConsulta e) => TextosConsulta.Estado.Texto(e);
}
