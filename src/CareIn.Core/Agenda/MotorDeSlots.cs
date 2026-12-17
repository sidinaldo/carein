using CareIn.Core.Tempo;

namespace CareIn.Core.Agenda;

/// <summary>Por que um horário pedido fora da oferta não cabe. A recepção vê isso antes de forçar.</summary>
public enum MotivoConflito { ForaDaGrade, Bloqueado, Feriado, Ocupado, Passado, Antecedencia }

public sealed record ConflitoDeHorario(MotivoConflito Motivo, IntervaloLocal? Com = null);

/// <summary>===================== O MOTOR DE SLOTS =====================
///
/// Domínio PURO: nada de EF, nada de relógio, nada de fuso — tudo chega pronto, em hora de parede da
/// clínica. Por isso se testa por unidade, caso a caso.
///
/// Entrada: o que sobra do dia (`Disponibilidade.DoDia`: turnos − feriado − bloqueios), as consultas
/// que já ocupam o profissional, a duração (a do tipo, ou a padrão do profissional), o "agora" e a
/// antecedência mínima da clínica.
///
/// Oferta: dentro de cada trecho livre, horários a cada `duração` a partir do começo do trecho (depois
/// de uma consulta marcada, a contagem recomeça no fim dela). Só entra horário que cabe inteiro no
/// trecho e que começa depois de `agora + antecedência`.
///
/// ENCAIXE NUNCA É AUTOMÁTICO: o motor não oferece horário em conflito. `Conflitos` diz por que um
/// horário pedido não cabe; forçar é decisão explícita de quem tem `forcar_encaixe`, e quem forçou
/// fica na trilha (na reserva, bloco 5).
/// ======================================================================</summary>
public static class MotorDeSlots
{
    public static IReadOnlyList<IntervaloLocal> Horarios(
        IReadOnlyList<IntervaloLocal> livre, IEnumerable<IntervaloLocal> ocupados, int duracaoMinutos,
        DateTime agoraLocal, int antecedenciaMinutos)
    {
        if (duracaoMinutos <= 0) throw new ArgumentOutOfRangeException(nameof(duracaoMinutos));
        var duracao = TimeSpan.FromMinutes(duracaoMinutos);
        var minimo = agoraLocal.AddMinutes(Math.Max(0, antecedenciaMinutos));

        var horarios = new List<IntervaloLocal>();
        foreach (var trecho in Disponibilidade.Livre(livre, ocupados))
        {
            for (var inicio = trecho.Inicio; inicio + duracao <= trecho.Fim; inicio += duracao)
            {
                if (inicio < minimo) continue;
                horarios.Add(new IntervaloLocal(inicio, inicio + duracao));
            }
        }
        return horarios;
    }

    /// <summary>Tudo o que impede o horário pedido. Vazio = cabe sem encaixe.</summary>
    public static IReadOnlyList<ConflitoDeHorario> Conflitos(
        IntervaloLocal pedido, IReadOnlyList<IntervaloLocal> turnos, bool feriado,
        IEnumerable<IntervaloLocal> bloqueios, IEnumerable<IntervaloLocal> ocupados,
        DateTime agoraLocal, int antecedenciaMinutos)
    {
        var conflitos = new List<ConflitoDeHorario>();
        if (pedido.Inicio < agoraLocal) conflitos.Add(new(MotivoConflito.Passado));
        else if (pedido.Inicio < agoraLocal.AddMinutes(Math.Max(0, antecedenciaMinutos)))
            conflitos.Add(new(MotivoConflito.Antecedencia));
        if (feriado) conflitos.Add(new(MotivoConflito.Feriado));
        if (!turnos.Any(t => t.Inicio <= pedido.Inicio && pedido.Fim <= t.Fim))
            conflitos.Add(new(MotivoConflito.ForaDaGrade));
        conflitos.AddRange(bloqueios.Where(b => b.Cruza(pedido)).Select(b => new ConflitoDeHorario(MotivoConflito.Bloqueado, b)));
        conflitos.AddRange(ocupados.Where(o => o.Cruza(pedido)).Select(o => new ConflitoDeHorario(MotivoConflito.Ocupado, o)));
        return conflitos;
    }
}
