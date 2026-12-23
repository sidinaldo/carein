using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;

namespace CareIn.Tests;

/// <summary>A fonte única da situação do número e do estado efetivo dos envios: nenhum resumo diz
/// "Ligado" ou "Funcionando" com o número caído, vencido ou com o modelo em análise.</summary>
public class SituacaoDoNumeroTests
{
    private static Conexao Oficial(Action<Conexao>? mudar = null)
    {
        var c = new Conexao { Nome = "Recepção", Canal = CanalWhatsapp.CloudApi, WabaId = "111", Status = StatusConexao.Conectado };
        mudar?.Invoke(c);
        return c;
    }

    private static ModeloMensagem Modelo(StatusModelo s, string waba = "111") => new() { Nome = "lembrete", WabaId = waba, Status = s };

    [Fact]
    public void A_CONFERENCIA_RECUSADA_VALE_MAIS_QUE_O_CONECTADO_DE_ANTES()
    {
        var s = SituacaoDoNumero.De(Oficial(c => c.ProblemaConferencia = "venceu"), true);
        Assert.Equal(("reconectar", EnvioDoNumero.Nenhum), (s.Codigo, s.Envio));
        Assert.DoesNotContain("Funcionando", s.Texto);
    }

    [Theory]
    [InlineData(StatusConexao.Desconectado, "desconectado")]
    [InlineData(StatusConexao.Offline, "fora_do_ar")]
    [InlineData(StatusConexao.NaoCriada, "nao_conectado")]
    [InlineData(StatusConexao.Conectando, "conectando")]
    public void SEM_CONEXAO_NADA_ENVIA_E_HA_CAUSA(StatusConexao status, string codigo)
    {
        var s = SituacaoDoNumero.De(Oficial(c => c.Status = status), true);
        Assert.Equal((codigo, EnvioDoNumero.Nenhum), (s.Codigo, s.Envio));
        Assert.NotNull(s.Causa);
    }

    [Fact]
    public void O_RESUMO_DIZ_QUE_NAO_ENVIA_E_ONDE_CORRIGIR()
    {
        var r = SituacaoDoEnvio.De(SituacaoDoEnvio.Lembretes, true, true, Oficial(c => c.Status = StatusConexao.Desconectado), false, true,
            [Modelo(StatusModelo.Aprovado)]);
        Assert.Equal(("nao_envia", "Ligados, mas não enviando: número desconectado", "/conexoes"), (r.Codigo, r.Texto, r.Rota));
    }

    [Theory]
    [InlineData(StatusModelo.Enviado, "Ligados, com envio limitado: modelo em análise")]
    [InlineData(StatusModelo.Rejeitado, "Ligados, com envio limitado: modelo reprovado")]
    [InlineData(StatusModelo.Aprovado, "Ligados")]
    public void O_MODELO_ENTRA_NO_RESUMO(StatusModelo status, string texto) =>
        Assert.Equal(texto, SituacaoDoEnvio.De(SituacaoDoEnvio.Lembretes, true, true, Oficial(), false, true, [Modelo(status)]).Texto);

    [Fact]
    public void PLANO_NUMERO_E_ESCOLHA()
    {
        string Texto(bool ativo, bool plano, Conexao? c, bool escolher, params ModeloMensagem?[] m) =>
            SituacaoDoEnvio.De(SituacaoDoEnvio.ListaDeEspera, ativo, plano, c, escolher, true, m).Texto;
        Assert.Equal("Desligada", Texto(false, true, null, false, (ModeloMensagem?)null));
        Assert.Equal("Ligada, mas não enviando: bloqueado pelo plano", Texto(true, false, Oficial(), false, Modelo(StatusModelo.Aprovado)));
        Assert.Equal("Ligada, mas não enviando: nenhum número conectado", Texto(true, true, null, false, (ModeloMensagem?)null));
        Assert.Equal("Ligada, mas não enviando: falta escolher o número", Texto(true, true, null, true, (ModeloMensagem?)null));
        Assert.Equal("Oferecendo vagas", Texto(true, true, Oficial(), false, Modelo(StatusModelo.Aprovado)));
        Assert.Equal("Ligada, com envio limitado: falta escolher o modelo", Texto(true, true, Oficial(), false, (ModeloMensagem?)null));
    }
}
