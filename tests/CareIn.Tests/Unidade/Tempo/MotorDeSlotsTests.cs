using CareIn.Core.Agenda;
using CareIn.Core.Tempo;

namespace CareIn.Tests.Unidade.Tempo;

/// <summary>Fase 2, bloco 4: o motor de slots, por unidade — almoço, bloqueio, duração diferente,
/// horário passado, antecedência mínima, grade com exceção e conflito de encaixe.</summary>
public sealed class MotorDeSlotsTests
{
    private static readonly DateOnly Dia = new(2030, 3, 4); // segunda
    private static readonly (int, TimeOnly, TimeOnly)[] Grade = [(1, new(8, 0), new(12, 0)), (1, new(14, 0), new(17, 0))];
    private static readonly DateTime Ontem = Dia.AddDays(-1).ToDateTime(new TimeOnly(12, 0));

    private static DateTime H(int h, int m = 0) => Dia.ToDateTime(new TimeOnly(h, m));
    private static IntervaloLocal I(int h1, int m1, int h2, int m2) => new(H(h1, m1), H(h2, m2));
    private static string[] Inicios(IEnumerable<IntervaloLocal> s) => s.Select(x => x.Inicio.ToString("HH:mm")).ToArray();

    private static IReadOnlyList<IntervaloLocal> Livre(IEnumerable<IntervaloLocal>? bloqueios = null,
        IEnumerable<(TimeOnly, TimeOnly)>? excecao = null, bool feriado = false) =>
        Disponibilidade.DoDia(Dia, Grade, excecao, feriado, bloqueios ?? []);

    [Fact]
    public void ALMOCO_NAO_TEM_HORARIO_E_A_TARDE_RECOMECA_NO_TURNO()
    {
        var s = MotorDeSlots.Horarios(Livre(), [], 60, Ontem, 0);
        Assert.Equal(["08:00", "09:00", "10:00", "11:00", "14:00", "15:00", "16:00"], Inicios(s));
    }

    [Fact]
    public void DURACAO_DIFERENTE_SO_OFERECE_O_QUE_CABE_INTEIRO()
    {
        var s = MotorDeSlots.Horarios(Livre(), [], 50, Ontem, 0);
        // 08:00, 08:50, 09:40, 10:30 (11:20 + 50 passa de 12:00); 14:00, 14:50, 15:40 (16:30 + 50 passa de 17:00)
        Assert.Equal(["08:00", "08:50", "09:40", "10:30", "14:00", "14:50", "15:40"], Inicios(s));
        Assert.Equal(16 + 12, MotorDeSlots.Horarios(Livre(), [], 15, Ontem, 0).Count); // 15 min: 4h de manhã, 3h à tarde
    }

    [Fact]
    public void BLOQUEIO_E_CONSULTA_MARCADA_TIRAM_HORARIOS_E_A_CONTAGEM_RECOMECA_DEPOIS()
    {
        var s = MotorDeSlots.Horarios(Livre([I(9, 0, 10, 0)]), [I(14, 0, 14, 45)], 30, Ontem, 0);
        Assert.Equal(["08:00", "08:30", "10:00", "10:30", "11:00", "11:30", "14:45", "15:15", "15:45", "16:15"], Inicios(s));
    }

    [Fact]
    public void HORARIO_PASSADO_E_ANTECEDENCIA_MINIMA_SAEM_DA_OFERTA()
    {
        var agora = H(9, 10);
        Assert.Equal(["10:00", "11:00", "14:00", "15:00", "16:00"], Inicios(MotorDeSlots.Horarios(Livre(), [], 60, agora, 0)));
        // Com 2h de antecedência, o primeiro horário é 11:10 → 14:00 (11:00 não serve).
        Assert.Equal(["14:00", "15:00", "16:00"], Inicios(MotorDeSlots.Horarios(Livre(), [], 60, agora, 120)));
    }

    [Fact]
    public void GRADE_COM_EXCECAO_E_FERIADO()
    {
        Assert.Equal(["09:00", "09:30"], Inicios(MotorDeSlots.Horarios(Livre(excecao: [(new(9, 0), new(10, 0))]), [], 30, Ontem, 0)));
        Assert.Empty(MotorDeSlots.Horarios(Livre(excecao: []), [], 30, Ontem, 0));
        Assert.Empty(MotorDeSlots.Horarios(Livre(feriado: true), [], 30, Ontem, 0));
    }

    [Fact]
    public void CONFLITOS_DIZEM_POR_QUE_O_HORARIO_NAO_CABE_E_HORARIO_LIVRE_NAO_TEM_CONFLITO()
    {
        var turnos = Disponibilidade.TurnosDoDia(Dia, Grade, null);
        Assert.Empty(MotorDeSlots.Conflitos(I(8, 0, 8, 30), turnos, false, [], [], Ontem, 0));

        var almoco = MotorDeSlots.Conflitos(I(12, 0, 12, 30), turnos, false, [], [], Ontem, 0);
        Assert.Equal([MotivoConflito.ForaDaGrade], almoco.Select(c => c.Motivo));

        var cheio = MotorDeSlots.Conflitos(I(9, 0, 9, 30), turnos, true, [I(9, 15, 10, 0)], [I(8, 45, 9, 15)], H(9, 5), 60);
        Assert.Equal([MotivoConflito.Passado, MotivoConflito.Feriado, MotivoConflito.Bloqueado, MotivoConflito.Ocupado],
            cheio.Select(c => c.Motivo));

        var cedo = MotorDeSlots.Conflitos(I(10, 0, 10, 30), turnos, false, [], [], H(9, 30), 60);
        Assert.Equal([MotivoConflito.Antecedencia], cedo.Select(c => c.Motivo));
    }
}
