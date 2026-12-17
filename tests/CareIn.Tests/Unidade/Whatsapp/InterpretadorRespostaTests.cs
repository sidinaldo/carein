using CareIn.Core.Confirmacao;

namespace CareIn.Tests.Unidade.Whatsapp;

/// <summary>Fase 3, bloco 3: a resposta ao lembrete, sem IA. Na dúvida, é da recepção.</summary>
public sealed class InterpretadorRespostaTests
{
    [Theory]
    [InlineData("1")]
    [InlineData("Sim")]
    [InlineData("sim, confirmo!")]
    [InlineData("Confirmado, obrigada 🙏")]
    [InlineData("ok")]
    [InlineData("👍")]
    [InlineData("Bom dia! Estarei lá")]
    [InlineData(" 1. ")]
    public void CONFIRMA(string texto) => Assert.Equal(IntencaoResposta.Confirmar, InterpretadorResposta.Interpretar(texto));

    [Theory]
    [InlineData("2")]
    [InlineData("Cancelar")]
    [InlineData("quero cancelar por favor")]
    [InlineData("sim, pode cancelar")]
    [InlineData("desmarca")]
    public void CANCELA(string texto) => Assert.Equal(IntencaoResposta.Cancelar, InterpretadorResposta.Interpretar(texto));

    [Theory]
    [InlineData("3")]
    [InlineData("remarcar")]
    [InlineData("Queria reagendar a consulta")]
    public void REMARCA(string texto) => Assert.Equal(IntencaoResposta.Remarcar, InterpretadorResposta.Interpretar(texto));

    [Theory]
    [InlineData("")]
    [InlineData("não")]
    [InlineData("não vou")]
    [InlineData("posso levar meu filho?")]
    [InlineData("confirmo, mas queria remarcar")]
    [InlineData("1 2")]
    [InlineData("12")]
    [InlineData("cancelar não, confirmar")]
    [InlineData("quem é?")]
    public void NA_DUVIDA_E_DA_RECEPCAO(string texto) =>
        Assert.Equal(IntencaoResposta.Ambigua, InterpretadorResposta.Interpretar(texto));

    [Fact]
    public void MENSAGEM_LONGA_NUNCA_E_INTERPRETADA() =>
        Assert.Equal(IntencaoResposta.Ambigua, InterpretadorResposta.Interpretar("sim " + new string('a', 90)));
}
