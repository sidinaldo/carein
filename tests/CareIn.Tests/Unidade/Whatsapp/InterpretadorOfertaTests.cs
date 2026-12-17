using CareIn.Core.Confirmacao;

namespace CareIn.Tests.Unidade.Whatsapp;

public sealed class InterpretadorOfertaTests
{
    [Theory]
    [InlineData("1", IntencaoOferta.Aceitar)]
    [InlineData("Sim", IntencaoOferta.Aceitar)]
    [InlineData("quero sim, obrigada!", IntencaoOferta.Aceitar)]
    [InlineData("aceito 👍", IntencaoOferta.Aceitar)]
    [InlineData("2", IntencaoOferta.Recusar)]
    [InlineData("não", IntencaoOferta.Recusar)]
    [InlineData("Não posso, obrigado", IntencaoOferta.Recusar)]
    [InlineData("não quero", IntencaoOferta.Recusar)]
    [InlineData("3", IntencaoOferta.Sair)]
    [InlineData("quero sair da lista", IntencaoOferta.Sair)]
    [InlineData("Não, pode me tirar da lista", IntencaoOferta.Sair)]
    [InlineData("não, aceito", IntencaoOferta.Ambigua)]
    [InlineData("1 ou 2?", IntencaoOferta.Ambigua)]
    [InlineData("que horas mesmo?", IntencaoOferta.Ambigua)]
    [InlineData("", IntencaoOferta.Ambigua)]
    public void Interpreta(string texto, IntencaoOferta esperada) => Assert.Equal(esperada, InterpretadorOferta.Interpretar(texto));
}
