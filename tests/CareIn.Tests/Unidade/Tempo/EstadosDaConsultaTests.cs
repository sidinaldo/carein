using CareIn.Core.Agenda;
using CareIn.Core.Entidades;

namespace CareIn.Tests.Unidade.Tempo;

/// <summary>Fase 2, bloco 5: transições de estado da consulta.</summary>
public sealed class EstadosDaConsultaTests
{
    private static readonly DateTime Agora = new(2030, 3, 4, 12, 0, 0);
    private static readonly DateTime Passado = Agora.AddHours(-2);
    private static readonly DateTime Futuro = Agora.AddHours(2);

    [Theory]
    [InlineData(EstadoConsulta.Agendada, EstadoConsulta.Confirmada)]
    [InlineData(EstadoConsulta.Agendada, EstadoConsulta.Cancelada)]
    [InlineData(EstadoConsulta.Confirmada, EstadoConsulta.Remarcada)]
    [InlineData(EstadoConsulta.Confirmada, EstadoConsulta.Atendida)]
    [InlineData(EstadoConsulta.Agendada, EstadoConsulta.Faltou)]
    public void TRANSICOES_VALIDAS(EstadoConsulta de, EstadoConsulta para) =>
        Assert.Null(EstadosDaConsulta.Recusa(de, para, Passado, Agora));

    [Theory]
    [InlineData(EstadoConsulta.Cancelada, EstadoConsulta.Confirmada)] // confirmar cancelada
    [InlineData(EstadoConsulta.Atendida, EstadoConsulta.Remarcada)]   // remarcar atendida
    [InlineData(EstadoConsulta.Remarcada, EstadoConsulta.Agendada)]
    [InlineData(EstadoConsulta.Faltou, EstadoConsulta.Atendida)]
    [InlineData(EstadoConsulta.Confirmada, EstadoConsulta.Agendada)]
    [InlineData(EstadoConsulta.Agendada, EstadoConsulta.Agendada)]
    public void TRANSICOES_INVALIDAS_SAO_RECUSADAS_COM_FRASE(EstadoConsulta de, EstadoConsulta para) =>
        Assert.False(string.IsNullOrEmpty(EstadosDaConsulta.Recusa(de, para, Passado, Agora)));

    [Fact]
    public void FALTA_E_ATENDIMENTO_SO_DEPOIS_DE_COMECAR()
    {
        Assert.Contains("depois", EstadosDaConsulta.Recusa(EstadoConsulta.Agendada, EstadoConsulta.Faltou, Futuro, Agora));
        Assert.Contains("depois", EstadosDaConsulta.Recusa(EstadoConsulta.Confirmada, EstadoConsulta.Atendida, Futuro, Agora));
        Assert.Null(EstadosDaConsulta.Recusa(EstadoConsulta.Agendada, EstadoConsulta.Cancelada, Futuro, Agora));
    }
}
