using CareIn.Core.Implantacao;

namespace CareIn.Tests.Unidade;

/// <summary>Dia, hora e duração como as agendas escrevem. O que não se lê é erro, nunca palpite.</summary>
public sealed class DataEHoraDaPlanilhaTests
{
    private static readonly DateOnly Hoje = new(2026, 12, 24);

    [Theory]
    [InlineData("15/01/2027", "14:30", "2027-01-15 14:30")]
    [InlineData("15/01/27", "14h30", "2027-01-15 14:30")]
    [InlineData("15.1.2027", "9h", "2027-01-15 09:00")]
    [InlineData("2027-01-15", "0930", "2027-01-15 09:30")]
    [InlineData("sexta-feira, 15/01/2027", "14:30:00", "2027-01-15 14:30")]
    [InlineData("Ter. 12/01/2027", "2:30 PM", "2027-01-12 14:30")]
    [InlineData("15/01/2027 14:30", null, "2027-01-15 14:30")]
    [InlineData("15/01/2027 às 14h30", "", "2027-01-15 14:30")]
    [InlineData("2027-01-15T14:30:00", null, "2027-01-15 14:30")]
    [InlineData("46402", "0.60416666666666663", "2027-01-15 14:30")]     // os números do Excel
    [InlineData("46402.604166666664", null, "2027-01-15 14:30")]
    [InlineData("15/01/2027", "46402.604166666664", "2027-01-15 14:30")]
    [InlineData("15/01/2027 00:00", "14:30", "2027-01-15 14:30")]        // a coluna Hora vence
    [InlineData("15/01/2027", "15/01/2027 14:30", "2027-01-15 14:30")]
    public void LE_DIA_E_HORA(string data, string? hora, string esperado)
    {
        var q = DataEHoraDaPlanilha.Ler(data, hora, Hoje);
        Assert.Null(q.ErroData);
        Assert.Null(q.ErroHora);
        Assert.Equal(esperado, $"{q.Data:yyyy-MM-dd} {q.Hora:HH:mm}");
        Assert.False(q.AnoSuposto);
    }

    [Theory]
    [InlineData("26/12", "2026-12-26")]
    [InlineData("15/01", "2027-01-15")]     // já passou neste ano: é o próximo
    public void SEM_ANO_E_A_PROXIMA_VEZ_E_AVISA(string data, string esperado)
    {
        var q = DataEHoraDaPlanilha.Ler(data, "9:00", Hoje);
        Assert.Equal(esperado, $"{q.Data:yyyy-MM-dd}");
        Assert.True(q.AnoSuposto);
    }

    [Theory]
    [InlineData("31/02/2027", "9:00", "Data inválida", null)]
    [InlineData("amanhã", "9:00", "Data inválida", null)]
    [InlineData("", "9:00", "Informe a data", null)]
    [InlineData("15/01/2027", "25:00", null, "Hora inválida")]
    [InlineData("15/01/2027", "9:75", null, "Hora inválida")]
    [InlineData("15/01/2027", "de manhã", null, "Hora inválida")]
    [InlineData("15/01/2027", "", null, "Informe a hora")]
    [InlineData("15/01/2027 cedo", "", null, "Hora inválida")]
    public void O_QUE_NAO_SE_LE_E_ERRO(string data, string hora, string? erroData, string? erroHora)
    {
        var q = DataEHoraDaPlanilha.Ler(data, hora, Hoje);
        if (erroData is null) Assert.Null(q.ErroData); else Assert.Contains(erroData, q.ErroData);
        if (erroHora is null) Assert.Null(q.ErroHora); else Assert.Contains(erroHora, q.ErroHora);
    }

    [Theory]
    [InlineData("30", 30)]
    [InlineData("45 min", 45)]
    [InlineData("1h", 60)]
    [InlineData("1h30", 90)]
    [InlineData("0:40", 40)]
    [InlineData("0.03125", 45)]
    [InlineData("meia hora", null)]
    public void LE_DURACAO(string texto, int? esperado) => Assert.Equal(esperado, DataEHoraDaPlanilha.LerDuracao(texto));
}
