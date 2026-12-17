using Microsoft.Extensions.Options;
using CareIn.Infra.CloudApi;

namespace CareIn.Tests.Unidade.Whatsapp;

/// <summary>LIB-XX: quem conecta pelo app do Nexora enquanto a Meta nao o publica.</summary>
public class WhatsAppConnectionPolicyTests
{
    private const string Softio = "1456455006382667";

    private static WhatsAppConnectionPolicy Politica(
        bool appIsLive = false, bool coexistencia = false, params string[] liberadas) =>
        new(Options.Create(new MetaWhatsAppSettings
        {
            AppIsLive = appIsLive,
            CoexistenceEnabled = coexistencia,
            OwnerBusinessId = Softio,
            AllowedTenantIds = liberadas.ToList()
        }));

    [Fact]
    public void APP_NAO_PUBLICADO_EMPRESA_NA_LISTA_CONECTA()
    {
        Assert.True(Politica(liberadas: "7").CanConnect(7));
    }

    [Fact]
    public void APP_NAO_PUBLICADO_EMPRESA_FORA_DA_LISTA_NAO_CONECTA()
    {
        Assert.False(Politica(liberadas: "7").CanConnect(8));
        Assert.False(Politica().CanConnect(7));
    }

    [Fact]
    public void APP_PUBLICADO_QUALQUER_EMPRESA_CONECTA()
    {
        var publicada = Politica(appIsLive: true);

        Assert.True(publicada.CanConnect(7));
        Assert.True(publicada.CanConnect(12345));
    }

    [Fact]
    public void SEM_A_COEXISTENCIA_LIGADA_NINGUEM_USA_NEM_A_EMPRESA_LIBERADA()
    {
        Assert.False(Politica(liberadas: "7").CanUseCoexistence(7));
        Assert.False(Politica(appIsLive: true).CanUseCoexistence(7));

        Assert.True(Politica(coexistencia: true, liberadas: "7").CanUseCoexistence(7));
        // Ligada, mas a empresa nao conecta: tambem nao.
        Assert.False(Politica(coexistencia: true, liberadas: "7").CanUseCoexistence(8));
    }

    [Fact]
    public void COM_O_APP_NAO_PUBLICADO_SO_O_PORTFOLIO_DONO_ENTRA()
    {
        var politica = Politica(liberadas: "7");

        Assert.True(politica.MustCheckOwner);
        Assert.True(politica.IsOwnerAllowed(Softio));
        Assert.True(politica.IsOwnerAllowed(" " + Softio + " "));
        Assert.False(politica.IsOwnerAllowed("999999999999999"));
        Assert.False(politica.IsOwnerAllowed(null));
    }

    [Fact]
    public void APP_PUBLICADO_DISPENSA_A_CONFERENCIA_DO_DONO()
    {
        var publicada = Politica(appIsLive: true);

        Assert.False(publicada.MustCheckOwner);
        Assert.True(publicada.IsOwnerAllowed("999999999999999"));
    }

    /// <summary>No deploy, uma variavel so: "7, 12". O que nao e id de empresa e ignorado.</summary>
    [Fact]
    public void A_LISTA_ACEITA_VIRGULA_E_IGNORA_O_QUE_NAO_E_ID()
    {
        var politica = Politica(liberadas: ["7, 12", "", "abc", "-3"]);

        Assert.True(politica.CanConnect(7));
        Assert.True(politica.CanConnect(12));
        Assert.False(politica.CanConnect(3));
        Assert.False(Politica(liberadas: [""]).CanConnect(0));
    }
}
