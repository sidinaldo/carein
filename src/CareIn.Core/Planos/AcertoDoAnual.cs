using CareIn.Core.Entidades;

namespace CareIn.Core.Planos;

/// <summary>Uma cobrança PAGA do ano em curso, como o acerto a enxerga.</summary>
public sealed record PagoNoCiclo(TipoCobranca Tipo, int MesDoCiclo, int Meses, int Adicionais, int ValorLiquidoCentavos);

/// <summary>O resultado do cancelamento: quanto os meses usados custariam no preço mensal, quanto foi
/// pago, e o que sobra para cobrar (perdeu o desconto) ou devolver (pagou o ano à vista).</summary>
public sealed record Acerto(int MesesUsados, int ValorCheioCentavos, int ValorPagoCentavos, int CobrarCentavos, int DevolverCentavos);

/// <summary>===================== CANCELAR O ANUAL ANTES DE 12 MESES =====================
///
/// Regras do Sidinaldo (2026-12-17, pelo Muse): sem multa, perde SÓ o desconto. A clínica usa até o fim
/// do período já pago e nada se apaga. Quem pagou o ano à vista recebe de volta o proporcional dos meses
/// não usados, recalculando os meses usados pelo PREÇO MENSAL. Profissional adicional no anual: R$ 25
/// por mês (contra R$ 29 no mensal), cobrado a partir do mês em que entra.
///
/// Função pura (testada à parte):
///   - "cheio" = os meses usados no preço mensal: base mensal por mês + adicional MENSAL por
///     profissional adicional em cada mês usado;
///   - anual em 12x: meses usados = parcelas pagas; acerto = cheio − pago (o desconto dos meses usados),
///     cobrado uma vez; nada a devolver;
///   - anual à vista: meses usados = o mês do ano em curso (o mês começado conta inteiro); devolve
///     pago − cheio, se positivo; nunca cobra a mais de quem pagou à vista.
/// ======================================================================================</summary>
public static class AcertoDoAnual
{
    public static Acerto Calcular(Periodicidade periodicidade, int mensalBaseCentavos, int adicionalMensalCentavos,
        IReadOnlyList<PagoNoCiclo> pagos, int mesAtualDoCiclo)
    {
        switch (periodicidade)
        {
            case Periodicidade.AnualParcelado:
            {
                var parcelas = pagos.Where(p => p.Tipo == TipoCobranca.ParcelaAnual).ToList();
                var cheio = parcelas.Sum(p => mensalBaseCentavos + p.Adicionais * adicionalMensalCentavos);
                var pago = parcelas.Sum(p => p.ValorLiquidoCentavos);
                return new Acerto(parcelas.Count, cheio, pago, Math.Max(0, cheio - pago), 0);
            }
            case Periodicidade.AnualAVista:
            {
                var usados = Math.Clamp(mesAtualDoCiclo, 1, 12);
                var doAno = pagos.Where(p => p.Tipo is TipoCobranca.Anuidade or TipoCobranca.AdicionalAnual).ToList();
                if (doAno.Count == 0) return new Acerto(0, 0, 0, 0, 0);
                var mesesDeAdicional = doAno.Sum(p => p.Adicionais * Sobreposicao(p.MesDoCiclo, p.Meses, usados));
                var cheio = usados * mensalBaseCentavos + mesesDeAdicional * adicionalMensalCentavos;
                var pago = doAno.Sum(p => p.ValorLiquidoCentavos);
                return new Acerto(usados, cheio, pago, 0, Math.Max(0, pago - cheio));
            }
            default:
                return new Acerto(0, 0, 0, 0, 0);
        }
    }

    /// <summary>Quantos dos meses 1..usados a cobrança (que vale de `mes` a `mes+meses−1`) cobre.</summary>
    public static int Sobreposicao(int mes, int meses, int usados) =>
        Math.Max(0, Math.Min(usados, mes + meses - 1) - mes + 1);

    /// <summary>Em que mês (1 a 12) do ano contratado está `agora`. O mês começado conta.</summary>
    public static int MesDoCiclo(DateTime cicloInicioUtc, DateTime agoraUtc)
    {
        var mes = 1;
        while (mes < 12 && cicloInicioUtc.AddMonths(mes) <= agoraUtc) mes++;
        return mes;
    }
}
