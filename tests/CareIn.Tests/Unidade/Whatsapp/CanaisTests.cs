using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;

namespace CareIn.Tests.Unidade.Whatsapp;

/// <summary>As regras de canal que valem para os dois: o texto dos enums (é o que vai para o banco,
/// com CHECK, e para a API), o oficial fora do plano e o evento de conexão.</summary>
public class CanaisTests
{
    [Fact]
    public void O_TEXTO_DOS_ENUMS_VAI_E_VOLTA_E_E_MINUSCULO()
    {
        Confere(TextosWhatsapp.Canal);
        Confere(TextosWhatsapp.Status);
        Confere(TextosWhatsapp.Categoria);
        Confere(TextosWhatsapp.StatusModelo);
        Confere(TextosWhatsapp.Qualidade);
        Confere(TextosWhatsapp.StatusWaba);
        Confere(TextosWhatsapp.TipoEvento);
        Confere(TextosWhatsapp.Severidade);

        Assert.Equal("cloud_api", CanalWhatsapp.CloudApi.ParaApi());
        Assert.Equal("nao_criada", StatusConexao.NaoCriada.ParaApi());
        Assert.Null(TextosWhatsapp.Canal.DoTexto("CloudApi"));
    }

    private static void Confere<T>(MapaDeTexto<T> mapa) where T : struct, Enum
    {
        foreach (var valor in Enum.GetValues<T>())
        {
            var texto = mapa.Texto(valor);
            Assert.Equal(texto.ToLowerInvariant(), texto);
            Assert.Equal(valor, mapa.DoTexto(texto));
        }
    }

    /// <summary>Fora do plano, o oficial só recebe. O QR nunca é barrado por isso.</summary>
    [Fact]
    public void OFICIAL_FORA_DO_PLANO_NAO_ENVIA_E_O_QR_SEGUE_NORMAL()
    {
        Assert.True(OficialForaDoPlano.Bloqueia(CanalWhatsapp.CloudApi, oficialLiberado: false));
        Assert.False(OficialForaDoPlano.Bloqueia(CanalWhatsapp.CloudApi, oficialLiberado: true));
        Assert.False(OficialForaDoPlano.Bloqueia(CanalWhatsapp.Evolution, oficialLiberado: false));
    }

    /// <summary>O QR manda texto livre a qualquer hora; o oficial, só com a janela aberta.</summary>
    [Fact]
    public void QR_ENVIA_TEXTO_LIVRE_A_QUALQUER_HORA()
    {
        var agora = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(Janela24h.PermiteTextoLivre(CanalWhatsapp.Evolution, null, agora));
        Assert.True(Janela24h.PermiteTextoLivre(CanalWhatsapp.Evolution, agora.AddDays(-30), agora));
        Assert.False(Janela24h.PermiteTextoLivre(CanalWhatsapp.CloudApi, agora.AddDays(-2), agora));
    }

    /// <summary>Uma queda chega como "close", "connecting", "connecting": o aviso sai UMA vez.</summary>
    [Fact]
    public void O_EVENTO_DE_CONEXAO_SO_SAI_QUANDO_ALGO_QUE_A_TELA_MOSTRA_MUDA()
    {
        var conexao = new Conexao { Id = 7, Nome = "Recepção", Status = StatusConexao.Conectado, Numero = "5584988887777" };

        var antes = EventoDeConexao.FotoDe(conexao);
        conexao.Status = StatusConexao.Desconectado;
        var queda = EventoDeConexao.Montar(antes, conexao);
        Assert.NotNull(queda);
        Assert.Equal("desconectado", queda.Status);
        Assert.Contains("Recepção", queda.Aviso);

        var deNovo = EventoDeConexao.FotoDe(conexao);
        conexao.Status = StatusConexao.Conectando;
        var reconectando = EventoDeConexao.Montar(deNovo, conexao);
        Assert.NotNull(reconectando);
        Assert.Null(reconectando.Aviso);

        Assert.Null(EventoDeConexao.Montar(EventoDeConexao.FotoDe(conexao), conexao));
    }

    [Fact]
    public void A_SAIDA_AUTOMATICA_DESCARTADA_DIZ_POR_QUE()
    {
        Assert.False(SaidaAutomatica.TextoLivre.Descartada);
        var nao = SaidaAutomatica.NaoSai(OficialForaDoPlano.Motivo);
        Assert.True(nao.Descartada);
        Assert.Equal(OficialForaDoPlano.Motivo, nao.Motivo);
    }
}
