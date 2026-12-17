using CareIn.Core.Entidades;

namespace CareIn.Core.Agenda;

/// <summary>===================== A MÁQUINA DE ESTADOS DA CONSULTA =====================
///
///   agendada ─┬─▶ confirmada ─┬─▶ atendida
///             │               ├─▶ faltou
///             │               ├─▶ cancelada
///             │               └─▶ remarcada
///             ├─▶ atendida / faltou / cancelada / remarcada
///   solicitada ─┬─▶ agendada (a recepção aprova o pedido do portal)
///               └─▶ cancelada (a recepção recusa)
///   agendada / confirmada ─▶ aguardando (check-in, só no dia) ─┬─▶ em_atendimento (chamar) ─▶ atendida
///                                                            ├─▶ atendida
///                                                            └─▶ agendada / confirmada (desfazer chegada)
///
/// `aguardando` e `em_atendimento` só se alcançam por check-in e chamar — nunca pela troca de estado
/// comum. Quem já chegou não "falta": se foi embora sem ser atendido, desfaz-se a chegada.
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
            EstadoConsulta.Faltou, EstadoConsulta.Atendida, EstadoConsulta.Aguardando],
        [EstadoConsulta.Confirmada] = [EstadoConsulta.Cancelada, EstadoConsulta.Remarcada,
            EstadoConsulta.Faltou, EstadoConsulta.Atendida, EstadoConsulta.Aguardando],
        [EstadoConsulta.Aguardando] = [EstadoConsulta.EmAtendimento, EstadoConsulta.Atendida,
            EstadoConsulta.Agendada, EstadoConsulta.Confirmada],
        [EstadoConsulta.EmAtendimento] = [EstadoConsulta.Atendida],
        // Pedido do portal aguardando a recepção: aprovar (agendada) ou recusar (cancelada).
        [EstadoConsulta.Solicitada] = [EstadoConsulta.Agendada, EstadoConsulta.Cancelada],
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
        // Chegou e foi atendido antes do horário: vale. Sem chegada, atendida/faltou só depois do início.
        if (para is EstadoConsulta.Faltou or EstadoConsulta.Atendida && inicioUtc > agoraUtc
            && de is not (EstadoConsulta.Aguardando or EstadoConsulta.EmAtendimento))
            return $"Só dá para marcar como {Nome(para)} depois que a consulta começa.";
        return null;
    }

    public static string Nome(EstadoConsulta e) => TextosConsulta.Estado.Texto(e);
}
