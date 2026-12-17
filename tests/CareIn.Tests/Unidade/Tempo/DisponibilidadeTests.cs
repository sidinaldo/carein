using CareIn.Core.Entidades;
using CareIn.Core.Tempo;

namespace CareIn.Tests.Unidade.Tempo;

/// <summary>Fase 2, bloco 3: grade, exceção, feriado e bloqueios (inclusive recorrentes), sem banco.</summary>
public sealed class DisponibilidadeTests
{
    private const string Fortaleza = "America/Fortaleza"; // UTC-3, sem horário de verão
    private static readonly DateOnly Segunda = new(2027, 3, 1);
    private static readonly (int, TimeOnly, TimeOnly)[] Grade =
    [
        (1, new(8, 0), new(12, 0)), (1, new(14, 0), new(18, 0)), // segunda: manhã e tarde (almoço no meio)
        (5, new(8, 0), new(12, 0))                               // sexta: só manhã
    ];

    private static DateTime H(DateOnly d, int h, int m = 0) => d.ToDateTime(new TimeOnly(h, m));

    [Fact]
    public void GRADE_DO_DIA_TEM_O_ALMOCO_COMO_BURACO_E_DIA_SEM_GRADE_E_VAZIO()
    {
        var turnos = Disponibilidade.TurnosDoDia(Segunda, Grade, null);
        Assert.Equal([new(H(Segunda, 8), H(Segunda, 12)), new IntervaloLocal(H(Segunda, 14), H(Segunda, 18))], turnos);
        Assert.Empty(Disponibilidade.TurnosDoDia(Segunda.AddDays(1), Grade, null)); // terça
    }

    [Fact]
    public void EXCECAO_SUBSTITUI_O_DIA_E_SEM_TURNO_FECHA_O_DIA()
    {
        var soManha = Disponibilidade.TurnosDoDia(Segunda, Grade, [(new(9, 0), new(11, 0))]);
        Assert.Equal([new IntervaloLocal(H(Segunda, 9), H(Segunda, 11))], soManha);
        Assert.Empty(Disponibilidade.TurnosDoDia(Segunda, Grade, []));
    }

    [Fact]
    public void FERIADO_FECHA_O_DIA_E_BLOQUEIO_RECORTA_O_TURNO()
    {
        Assert.Empty(Disponibilidade.DoDia(Segunda, Grade, null, feriado: true, []));

        var livre = Disponibilidade.DoDia(Segunda, Grade, null, false,
            [new(H(Segunda, 10), H(Segunda, 15))]);
        Assert.Equal([new(H(Segunda, 8), H(Segunda, 10)), new IntervaloLocal(H(Segunda, 15), H(Segunda, 18))], livre);
    }

    [Fact]
    public void BLOQUEIO_PONTUAL_E_CONVERTIDO_PARA_A_HORA_DA_CLINICA()
    {
        // 13:00 UTC = 10:00 em Fortaleza.
        var o = Bloqueios.Ocorrencias(new DateTime(2027, 3, 1, 13, 0, 0), new DateTime(2027, 3, 1, 15, 0, 0),
            RecorrenciaBloqueio.Nenhuma, null, Fortaleza, H(Segunda, 0), H(Segunda.AddDays(1), 0)).ToList();
        Assert.Equal([new IntervaloLocal(H(Segunda, 10), H(Segunda, 12))], o);
    }

    [Fact]
    public void BLOQUEIO_SEMANAL_REPETE_ATE_A_DATA_FINAL_E_NAO_ANTES_DE_COMECAR()
    {
        var ini = new DateTime(2027, 3, 1, 17, 0, 0); // segunda 14:00 local
        var fim = new DateTime(2027, 3, 1, 19, 0, 0);
        var ate = new DateOnly(2027, 3, 22);

        var dia = new DateOnly(2027, 3, 15);
        Assert.Single(Bloqueios.Ocorrencias(ini, fim, RecorrenciaBloqueio.Semanal, ate, Fortaleza, H(dia, 0), H(dia.AddDays(1), 0)));
        var depois = new DateOnly(2027, 3, 29);
        Assert.Empty(Bloqueios.Ocorrencias(ini, fim, RecorrenciaBloqueio.Semanal, ate, Fortaleza, H(depois, 0), H(depois.AddDays(1), 0)));
        var antes = new DateOnly(2027, 2, 22);
        Assert.Empty(Bloqueios.Ocorrencias(ini, fim, RecorrenciaBloqueio.Semanal, null, Fortaleza, H(antes, 0), H(antes.AddDays(1), 0)));

        // Num mês, 4 segundas (1, 8, 15, 22) até a data final.
        var mes = Bloqueios.Ocorrencias(ini, fim, RecorrenciaBloqueio.Semanal, ate, Fortaleza,
            H(new DateOnly(2027, 3, 1), 0), H(new DateOnly(2027, 4, 1), 0)).ToList();
        Assert.Equal(4, mes.Count);
        Assert.All(mes, o => Assert.Equal(14, o.Inicio.Hour));
    }

    [Fact]
    public void BLOQUEIO_ANUAL_VOLTA_NA_MESMA_DATA_ANOS_DEPOIS()
    {
        var ini = new DateTime(2027, 7, 1, 3, 0, 0); // 01/07 00:00 local
        var fim = new DateTime(2027, 7, 16, 3, 0, 0); // férias de julho, 15 dias
        var dia = new DateOnly(2031, 7, 10);
        var o = Bloqueios.Ocorrencias(ini, fim, RecorrenciaBloqueio.Anual, null, Fortaleza, H(dia, 0), H(dia.AddDays(1), 0)).Single();
        Assert.Equal(new DateTime(2031, 7, 1), o.Inicio);
        Assert.Equal(new DateTime(2031, 7, 16), o.Fim);
    }

    [Fact]
    public void FERIADOS_MOVEIS_SAEM_DA_PASCOA()
    {
        Assert.Equal(new DateOnly(2027, 3, 28), CalculadoraFeriados.Pascoa(2027));
        var n = CalculadoraFeriados.Nacionais(2027);
        Assert.Contains(n, f => f.Data == new DateOnly(2027, 3, 26) && f.Nome == "Sexta-feira Santa");
        Assert.Contains(n, f => f.Data == new DateOnly(2027, 5, 27) && f.Nome == "Corpus Christi");
        Assert.Equal(13, n.Count);
    }
}
