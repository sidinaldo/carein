using CareIn.Core.Entidades;
using CareIn.Core.Planos;

namespace CareIn.Tests.Unidade.Cobranca;

/// <summary>Regras do anual (Sidinaldo pelo Muse, 2026-12-17): cancelar antes de 12 meses não tem multa,
/// perde só o desconto; à vista devolve o proporcional, com os meses usados no preço mensal; adicional
/// do anual R$ 25/mês desde o mês em que entra.</summary>
public class AcertoDoAnualTests
{
    private static PagoNoCiclo Parcela(int mes, int adicionais, int valor) => new(TipoCobranca.ParcelaAnual, mes, 1, adicionais, valor);

    [Fact]
    public void ANUAL_EM_12X_CANCELADO_NO_3o_MES_PAGA_SO_O_DESCONTO_DOS_MESES_USADOS()
    {
        // Consultório: R$ 149 no mensal, R$ 127 no anual. 3 parcelas pagas.
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualParcelado, 14900, 0,
            [Parcela(1, 0, 12700), Parcela(2, 0, 12700), Parcela(3, 0, 12700)], 3);
        Assert.Equal(new Acerto(3, 3 * 14900, 3 * 12700, 3 * (14900 - 12700), 0), x);
    }

    [Fact]
    public void ANUAL_EM_12X_COM_ADICIONAL_RECALCULA_O_ADICIONAL_NO_PRECO_MENSAL()
    {
        // Clínica: R$ 249 / R$ 212; adicional R$ 29 / R$ 25. Mês 2 com 1 adicional.
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualParcelado, 24900, 2900,
            [Parcela(1, 0, 21200), Parcela(2, 1, 21200 + 2500)], 2);
        Assert.Equal(2 * 24900 + 2900 - (2 * 21200 + 2500), x.CobrarCentavos);
        Assert.Equal(0, x.DevolverCentavos);
    }

    [Fact]
    public void A_VISTA_DEVOLVE_O_PAGO_MENOS_OS_MESES_USADOS_NO_PRECO_MENSAL()
    {
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualAVista, 24900, 2900,
            [new PagoNoCiclo(TipoCobranca.Anuidade, 1, 12, 0, 12 * 21200)], 4);
        Assert.Equal(new Acerto(4, 4 * 24900, 12 * 21200, 0, 12 * 21200 - 4 * 24900), x);
    }

    [Fact]
    public void A_VISTA_CONTA_O_ADICIONAL_SO_NOS_MESES_EM_QUE_ELE_ESTEVE()
    {
        // Ano com 1 adicional desde o início + outro que entrou no mês 10 (3 meses a R$ 25).
        var pagos = new List<PagoNoCiclo>
        {
            new(TipoCobranca.Anuidade, 1, 12, 1, 12 * (21200 + 2500)),
            new(TipoCobranca.AdicionalAnual, 10, 3, 1, 3 * 2500)
        };
        var cedo = AcertoDoAnual.Calcular(Periodicidade.AnualAVista, 24900, 2900, pagos, 6);
        Assert.Equal(6 * 24900 + 6 * 2900, cedo.ValorCheioCentavos);          // o do mês 10 ainda não conta
        Assert.Equal(12 * 23700 + 7500 - (6 * 24900 + 6 * 2900), cedo.DevolverCentavos);
        var tarde = AcertoDoAnual.Calcular(Periodicidade.AnualAVista, 24900, 2900, pagos, 11);
        Assert.Equal(11 * 24900 + (11 + 2) * 2900, tarde.ValorCheioCentavos);
        Assert.Equal(0, tarde.DevolverCentavos);                               // à vista nunca paga a mais
        Assert.Equal(0, tarde.CobrarCentavos);
    }

    [Fact]
    public void MENSAL_NAO_TEM_ACERTO() =>
        Assert.Equal(new Acerto(0, 0, 0, 0, 0), AcertoDoAnual.Calcular(Periodicidade.Mensal, 14900, 0, [], 5));

    [Fact]
    public void MES_DO_CICLO_CONTA_O_MES_COMECADO()
    {
        var inicio = new DateTime(2027, 1, 10, 3, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1, AcertoDoAnual.MesDoCiclo(inicio, inicio));
        Assert.Equal(1, AcertoDoAnual.MesDoCiclo(inicio, inicio.AddMonths(1).AddSeconds(-1)));
        Assert.Equal(2, AcertoDoAnual.MesDoCiclo(inicio, inicio.AddMonths(1)));
        Assert.Equal(12, AcertoDoAnual.MesDoCiclo(inicio, inicio.AddMonths(15)));
        Assert.Equal(3, AcertoDoAnual.Sobreposicao(10, 3, 12));
        Assert.Equal(0, AcertoDoAnual.Sobreposicao(10, 3, 9));
        Assert.Equal(1, AcertoDoAnual.Sobreposicao(10, 3, 10));
    }

    [Fact]
    public void PLANO_CALCULA_PARCELA_DO_ANUAL_COM_ADICIONAL_DE_25()
    {
        var clinica = new Plano
        {
            PrecoMensalCentavos = 24900, ProfissionaisIncluidos = 5, PrecoProfissionalAdicionalCentavos = 2900,
            PrecoAnualParcelaCentavos = 21200, PrecoAnualProfissionalAdicionalCentavos = 2500
        };
        Assert.Equal(21200, clinica.ValorParcelaAnualCentavos(5));
        Assert.Equal(21200 + 2 * 2500, clinica.ValorParcelaAnualCentavos(7));
        Assert.Equal(24900 + 2 * 2900, clinica.ValorMensalCentavos(7));
        Assert.Null(new Plano { PrecoMensalCentavos = 14900 }.ValorParcelaAnualCentavos(1));
    }
}
