using CareIn.Core.Entidades;

namespace CareIn.Core.Planos;

/// <summary>Uma cobrança PAGA do ano em curso, como o acerto a enxerga.</summary>
/// <summary>Uma cobrança do ano em curso, como o acerto a enxerga: os meses que cobre, o preço CHEIO
/// (mensal) desses meses (`BaseMensal` + `Adicionais` × `AdicionalMensal`) e o que de fato entrou.
/// Crédito de profissional que saiu entra com `Adicionais` negativo e nada pago.</summary>
public sealed record PagoNoCiclo(TipoCobranca Tipo, int MesDoCiclo, int Meses, int Adicionais, int ValorLiquidoCentavos,
    int BaseMensalCentavos = 0, int AdicionalMensalCentavos = 0, int DescontoCentavos = 0, int DescontoMeses = 0);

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
///   - "cheio" = os meses usados no preço mensal: cada cobrança diz o preço cheio dos meses que cobre
///     (base mensal do plano da época + adicional MENSAL por profissional adicional); diferença de plano
///     (upgrade) e crédito de quem saiu entram como mais linhas de cobertura;
///   - anual em 12x: meses usados = parcelas pagas; acerto = cheio − pago (o desconto dos meses usados),
///     cobrado uma vez; nada a devolver;
///   - anual à vista: meses usados = o mês do ano em curso (o mês começado conta inteiro); devolve
///     pago − cheio, se positivo; nunca cobra a mais de quem pagou à vista.
/// ======================================================================================</summary>
public static class AcertoDoAnual
{
    public static Acerto Calcular(Periodicidade periodicidade, IReadOnlyList<PagoNoCiclo> pagos, int mesAtualDoCiclo)
    {
        if (periodicidade == Periodicidade.Mensal) return new Acerto(0, 0, 0, 0, 0);
        var usados = periodicidade == Periodicidade.AnualParcelado
            ? pagos.Count(p => p.Tipo == TipoCobranca.ParcelaAnual)
            : pagos.Any(p => p.Tipo == TipoCobranca.Anuidade) ? Math.Clamp(mesAtualDoCiclo, 1, 12) : 0;
        if (usados == 0) return new Acerto(0, 0, 0, 0, 0);
        var cheio = pagos.Sum(p => Sobreposicao(p.MesDoCiclo, p.Meses, usados) * (p.BaseMensalCentavos + p.Adicionais * p.AdicionalMensalCentavos));
        // O desconto que o CareIn deu nos meses usados fica com a clínica: não é o desconto do anual.
        cheio = Math.Max(0, cheio - pagos.Where(p => p.DescontoMeses > 0)
            .Sum(p => p.DescontoCentavos * Sobreposicao(p.MesDoCiclo, p.DescontoMeses, usados) / p.DescontoMeses));
        var pago = pagos.Sum(p => p.ValorLiquidoCentavos);
        return periodicidade == Periodicidade.AnualParcelado
            ? new Acerto(usados, cheio, pago, Math.Max(0, cheio - pago), 0)        // 12x: perde o desconto dos meses usados
            : new Acerto(usados, cheio, pago, 0, Math.Max(0, pago - cheio));       // à vista: devolve o resto, nunca cobra
    }

    /// <summary>Quantos meses do período pago ainda faltam a partir de agora, contando o mês começado
    /// (sem proporcional por dia). Pago até já passou = 0.</summary>
    public static int MesesRestantes(DateTime agoraUtc, DateTime? pagoAteUtc)
    {
        if (pagoAteUtc is not { } fim || fim <= agoraUtc) return 0;
        var n = 1;
        while (agoraUtc.AddMonths(n) < fim && n < 12) n++;
        return n;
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
