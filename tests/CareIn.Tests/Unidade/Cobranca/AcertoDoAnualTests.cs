using CareIn.Core.Entidades;
using CareIn.Core.Planos;

namespace CareIn.Tests.Unidade.Cobranca;

/// <summary>Regras do anual (Sidinaldo pelo Muse, 2026-12-17): cancelar antes de 12 meses não tem multa,
/// perde só o desconto; à vista devolve o proporcional, com os meses usados no preço mensal; adicional
/// do anual R$ 25/mês desde o mês em que entra.</summary>
public class AcertoDoAnualTests
{
    private static PagoNoCiclo Parcela(int mes, int adicionais, int valor, int base_ = 14900, int adicional = 0) =>
        new(TipoCobranca.ParcelaAnual, mes, 1, adicionais, valor, base_, adicional);

    [Fact]
    public void ANUAL_EM_12X_CANCELADO_NO_3o_MES_PAGA_SO_O_DESCONTO_DOS_MESES_USADOS()
    {
        // Consultório: R$ 149 no mensal, R$ 127 no anual. 3 parcelas pagas.
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualParcelado,
            [Parcela(1, 0, 12700), Parcela(2, 0, 12700), Parcela(3, 0, 12700)], 3);
        Assert.Equal(new Acerto(3, 3 * 14900, 3 * 12700, 3 * (14900 - 12700), 0), x);
    }

    [Fact]
    public void DESCONTO_DADO_PELO_CAREIN_NAO_E_COBRADO_DE_VOLTA_NO_CANCELAMENTO()
    {
        // 12x: 3 parcelas de R$ 127, as duas primeiras com 50%. O acerto é o mesmo de quem não teve desconto.
        var comDesconto = (int mes) => Parcela(mes, 0, 6350) with { DescontoCentavos = 6350, DescontoMeses = 1 };
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualParcelado, [comDesconto(1), comDesconto(2), Parcela(3, 0, 12700)], 3);
        Assert.Equal(3 * (14900 - 12700), x.CobrarCentavos);

        // À vista, R$ 2.544 com 50% nos 3 primeiros meses (R$ 318). No mês 2, fica o desconto de 2 meses.
        var ano = new PagoNoCiclo(TipoCobranca.Anuidade, 1, 12, 0, 254400 - 31800, 24900, 2900, 31800, 3);
        Assert.Equal(254400 - 31800 - (2 * 24900 - 21200), AcertoDoAnual.Calcular(Periodicidade.AnualAVista, [ano], 2).DevolverCentavos);
        // Depois do mês 3 o desconto já foi todo usado; nunca devolve mais do que entrou.
        Assert.Equal(254400 - 31800 - (6 * 24900 - 31800), AcertoDoAnual.Calcular(Periodicidade.AnualAVista, [ano], 6).DevolverCentavos);
    }

    [Fact]
    public void ANUAL_EM_12X_COM_ADICIONAL_RECALCULA_O_ADICIONAL_NO_PRECO_MENSAL()
    {
        // Clínica: R$ 249 / R$ 212; adicional R$ 29 / R$ 25. Mês 2 com 1 adicional.
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualParcelado,
            [Parcela(1, 0, 21200, 24900, 2900), Parcela(2, 1, 21200 + 2500, 24900, 2900)], 2);
        Assert.Equal(2 * 24900 + 2900 - (2 * 21200 + 2500), x.CobrarCentavos);
        Assert.Equal(0, x.DevolverCentavos);
    }

    [Fact]
    public void A_VISTA_DEVOLVE_O_PAGO_MENOS_OS_MESES_USADOS_NO_PRECO_MENSAL()
    {
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualAVista,
            [new PagoNoCiclo(TipoCobranca.Anuidade, 1, 12, 0, 12 * 21200, 24900, 2900)], 4);
        Assert.Equal(new Acerto(4, 4 * 24900, 12 * 21200, 0, 12 * 21200 - 4 * 24900), x);
    }

    [Fact]
    public void A_VISTA_CONTA_O_ADICIONAL_SO_NOS_MESES_EM_QUE_ELE_ESTEVE()
    {
        // Ano com 1 adicional desde o início + outro que entrou no mês 10 (3 meses a R$ 25).
        var pagos = new List<PagoNoCiclo>
        {
            new(TipoCobranca.Anuidade, 1, 12, 1, 12 * (21200 + 2500), 24900, 2900),
            new(TipoCobranca.AdicionalAnual, 10, 3, 1, 3 * 2500, 0, 2900)
        };
        var cedo = AcertoDoAnual.Calcular(Periodicidade.AnualAVista, pagos, 6);
        Assert.Equal(6 * 24900 + 6 * 2900, cedo.ValorCheioCentavos);          // o do mês 10 ainda não conta
        Assert.Equal(12 * 23700 + 7500 - (6 * 24900 + 6 * 2900), cedo.DevolverCentavos);
        var tarde = AcertoDoAnual.Calcular(Periodicidade.AnualAVista, pagos, 11);
        Assert.Equal(11 * 24900 + (11 + 2) * 2900, tarde.ValorCheioCentavos);
        Assert.Equal(0, tarde.DevolverCentavos);                               // à vista nunca paga a mais
        Assert.Equal(0, tarde.CobrarCentavos);
    }

    [Fact]
    public void CREDITO_DE_QUEM_SAIU_E_UPGRADE_ENTRAM_NO_ACERTO_DO_A_VISTA()
    {
        // Ano à vista com 1 adicional (R$ 2.844). Ele sai no mês 3: crédito dos meses 4..12 (9 × R$ 25).
        // Outro entra no mês 6 e é coberto pelo crédito (nada pago). Cancela no mês 8.
        var pagos = new List<PagoNoCiclo>
        {
            new(TipoCobranca.Anuidade, 1, 12, 1, 284400, 24900, 2900),
            new(TipoCobranca.CreditoAdicional, 4, 9, -1, 0, 0, 2900),
            new(TipoCobranca.AdicionalAnual, 6, 7, 1, 0, 0, 2900)
        };
        var x = AcertoDoAnual.Calcular(Periodicidade.AnualAVista, pagos, 8);
        // Usou 8 meses de base e 6 meses de adicional (1–3 e 6–8), no preço mensal.
        Assert.Equal(8 * 24900 + 6 * 2900, x.ValorCheioCentavos);
        Assert.Equal(284400 - (8 * 24900 + 6 * 2900), x.DevolverCentavos);

        // Consultório à vista (12 × 127), upgrade para Clínica no mês 5: diferença do anual pelos 8 meses que
        // faltam; no acerto, os meses 5+ contam pelo mensal da Clínica.
        var up = new List<PagoNoCiclo>
        {
            new(TipoCobranca.Anuidade, 1, 12, 0, 12 * 12700, 14900, 0),
            new(TipoCobranca.DiferencaPlano, 5, 8, 0, 8 * (21200 - 12700), 24900 - 14900, 0)
        };
        var y = AcertoDoAnual.Calcular(Periodicidade.AnualAVista, up, 6);
        Assert.Equal(4 * 14900 + 2 * 24900, y.ValorCheioCentavos);
        Assert.Equal(12 * 12700 + 8 * 8500 - (4 * 14900 + 2 * 24900), y.DevolverCentavos);
    }

    [Fact]
    public void MESES_RESTANTES_CONTAM_O_MES_COMECADO()
    {
        var agora = new DateTime(2027, 3, 15, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(0, AcertoDoAnual.MesesRestantes(agora, null));
        Assert.Equal(0, AcertoDoAnual.MesesRestantes(agora, agora.AddDays(-1)));
        Assert.Equal(1, AcertoDoAnual.MesesRestantes(agora, agora.AddDays(3)));
        Assert.Equal(1, AcertoDoAnual.MesesRestantes(agora, agora.AddMonths(1)));
        Assert.Equal(2, AcertoDoAnual.MesesRestantes(agora, agora.AddMonths(1).AddHours(1)));
        Assert.Equal(8, AcertoDoAnual.MesesRestantes(agora, agora.AddMonths(8)));
    }

    [Fact]
    public void MENSAL_NAO_TEM_ACERTO() =>
        Assert.Equal(new Acerto(0, 0, 0, 0, 0), AcertoDoAnual.Calcular(Periodicidade.Mensal, [], 5));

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
