using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;

namespace CareIn.Tests.Unidade.Tempo;

/// <summary>Fase 3, bloco 2: quando cada lembrete sai, até quando serve e o texto livre.</summary>
public sealed class AgendaDeLembretesTests
{
    private static readonly TimeOnly Oito = new(8, 0);
    private static readonly TimeOnly Vinte = new(20, 0);

    private static DateTime? Planejar(TipoLembrete tipo, int hora, int minuto = 0) =>
        AgendaDeLembretes.Planejar(tipo, new DateTime(2030, 3, 5, hora, minuto, 0), Oito, Vinte);

    [Fact]
    public void VESPERA_NA_MESMA_HORA_DO_DIA_ANTERIOR() =>
        Assert.Equal(new DateTime(2030, 3, 4, 14, 30, 0), Planejar(TipoLembrete.D1, 14, 30));

    [Fact]
    public void VESPERA_DE_CONSULTA_CEDO_SAI_NO_INICIO_DA_FAIXA() =>
        Assert.Equal(new DateTime(2030, 3, 4, 8, 0, 0), Planejar(TipoLembrete.D1, 7));

    [Fact]
    public void VESPERA_DE_CONSULTA_TARDE_SAI_NO_FIM_DA_FAIXA() =>
        Assert.Equal(new DateTime(2030, 3, 4, 20, 0, 0), Planejar(TipoLembrete.D1, 21));

    [Fact]
    public void DUAS_HORAS_ANTES() =>
        Assert.Equal(new DateTime(2030, 3, 5, 12, 0, 0), Planejar(TipoLembrete.H2, 14));

    [Fact]
    public void DUAS_HORAS_ANTES_DE_CONSULTA_AS_9_SAI_AS_8() =>
        Assert.Equal(new DateTime(2030, 3, 5, 8, 0, 0), Planejar(TipoLembrete.H2, 9));

    [Fact]
    public void DUAS_HORAS_ANTES_SEM_MEIA_HORA_DE_FOLGA_NAO_SAI() =>
        Assert.Null(Planejar(TipoLembrete.H2, 8, 20));

    [Fact]
    public void DUAS_HORAS_ANTES_DE_CONSULTA_A_NOITE_SAI_NO_FIM_DA_FAIXA() =>
        Assert.Equal(new DateTime(2030, 3, 5, 20, 0, 0), Planejar(TipoLembrete.H2, 23));

    [Fact]
    public void VALIDADE_E_ESPERA()
    {
        var inicio = new DateTime(2030, 3, 5, 14, 0, 0, DateTimeKind.Utc);
        Assert.Equal(inicio.AddHours(-3), AgendaDeLembretes.Validade(TipoLembrete.D1, inicio));
        Assert.Equal(inicio.AddMinutes(-15), AgendaDeLembretes.Validade(TipoLembrete.H2, inicio));
        Assert.Equal(TimeSpan.FromMinutes(1), AgendaDeLembretes.Espera(1));
        Assert.True(AgendaDeLembretes.Espera(3) > AgendaDeLembretes.Espera(2));
        Assert.Equal(AgendaDeLembretes.Espera(7), AgendaDeLembretes.Espera(50));
    }

    [Fact]
    public void TEXTO_LIVRE_SO_COM_NOME_CLINICA_PROFISSIONAL_DATA_E_HORA()
    {
        var dados = new DadosDoModelo("Maria", "Clínica Sol", "Dra. Ana", new DateTime(2030, 3, 5, 14, 30, 0));
        var vespera = AgendaDeLembretes.TextoLivre(TipoLembrete.D1, dados, new DateTime(2030, 3, 4, 9, 0, 0));
        Assert.Contains("Maria", vespera);
        Assert.Contains("Dra. Ana", vespera);
        Assert.Contains("Clínica Sol", vespera);
        Assert.Contains("14:30", vespera);
        Assert.DoesNotContain("{{", vespera);
        Assert.DoesNotContain("{{", AgendaDeLembretes.TextoLivre(TipoLembrete.H2, dados, new DateTime(2030, 3, 5, 12, 0, 0)));
    }

    /// <summary>"Amanhã" só na véspera: o lembrete de teste sai dias antes, e o atrasado pode virar o dia.</summary>
    [Theory]
    [InlineData("2030-03-04T23:59", "consulta amanhã, ")]
    [InlineData("2030-03-05T00:01", "consulta hoje, ")]
    [InlineData("2030-03-01T09:00", "consulta na terça-feira, 05/03, às 14:30")]
    public void O_DIA_DITO_NO_LEMBRETE_E_O_DIA_DA_CONSULTA(string envio, string trecho)
    {
        var dados = new DadosDoModelo("Maria", "Clínica Sol", "Dra. Ana", new DateTime(2030, 3, 5, 14, 30, 0));
        Assert.Contains(trecho, AgendaDeLembretes.TextoLivre(TipoLembrete.D1, dados, DateTime.Parse(envio, System.Globalization.CultureInfo.InvariantCulture)));
        var sabado = dados with { Horario = new DateTime(2030, 3, 9, 8, 0, 0) };
        Assert.Contains("consulta no sábado, 09/03, às 08:00", AgendaDeLembretes.TextoLivre(TipoLembrete.D1, sabado, new DateTime(2030, 3, 1)));
    }
}
