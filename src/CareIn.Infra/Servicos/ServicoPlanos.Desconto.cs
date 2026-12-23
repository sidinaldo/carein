using System.Globalization;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Planos;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CareIn.Infra.Servicos;

/// <summary>===================== DESCONTO DE UMA CLÍNICA (SÓ O OPERADOR DÁ) =====================
///
/// A assinatura no gateway continua no valor CHEIO; o desconto baixa o valor de cada cobrança gerada,
/// como o crédito já fazia. Assim ele acaba sozinho (a cobrança seguinte nasce cheia) e o webhook segue
/// exigindo o valor exato, agora o da cobrança.
///   • conta por MÊS: a mensalidade e a parcela do anual gastam 1; a anuidade gasta até 12, e só os meses
///     cobertos têm desconto (3 cobranças com desconto não viram um ano inteiro ao passar para o à vista);
///   • primeiro o desconto, depois o crédito, e nunca abaixo do mínimo do gateway;
///   • só cobranças da assinatura: as avulsas (adicional, diferença de plano, acerto) saem cheias;
///   • cobrança cancelada sem pagamento devolve o desconto que usou;
///   • cancelar o anual não cobra de volta o desconto dos meses usados (`AcertoDoAnual`).
/// ==========================================================================================</summary>
public sealed partial class ServicoPlanos
{
    private static int ValorDoDesconto(int cheio, int percentual, int meses, int comDesconto) =>
        (int)Math.Min(Math.Round((decimal)cheio * percentual * comDesconto / (100 * meses), MidpointRounding.AwayFromZero),
            Math.Max(0, cheio - MinimoNoGateway));

    private static bool TemDesconto(TipoCobranca t) => t is TipoCobranca.Mensalidade or TipoCobranca.ParcelaAnual or TipoCobranca.Anuidade;

    private Task<DescontoDaClinica?> DescontoVigenteAsync(long clinicaId, CancellationToken ct) =>
        db.DescontosDaClinica.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.ClinicaId == clinicaId && d.EncerradoEm == null, ct);

    /// <summary>Uma cobrança que acabou de nascer (valor cheio): entra o desconto, e o crédito no que sobrar.</summary>
    private async Task AplicarAbatimentosAsync(AssinaturaClinica a, Cobranca c, string? ip, CancellationToken ct)
    {
        if (await DescontoVigenteAsync(a.ClinicaId, ct) is { } d) await AplicarDescontoAsync(a, c, d, ip, ct);
        await AplicarCreditoAsync(a, c, ip, ct);
    }

    private async Task<bool> AplicarDescontoAsync(AssinaturaClinica a, Cobranca c, DescontoDaClinica d, string? ip, CancellationToken ct)
    {
        if (d.Restantes <= 0 || c.DescontoId is not null || c.Situacao != SituacaoCobranca.Pendente || c.IdNoGateway is not { } idp
            || !TemDesconto(c.Tipo)) return false;
        var cheio = c.ValorCentavos + c.CreditoAplicadoCentavos;
        var meses = Math.Min(d.Restantes, c.Meses);
        if (ValorDoDesconto(cheio, d.Percentual, c.Meses, meses) == 0) return false;
        c.DescontoId = d.Id;
        c.DescontoMeses = meses;
        Abater(a, c, cheio, d.Percentual);
        await gateway.AlterarValorPagamentoAsync(idp, c.ValorCentavos, ct);
        d.Restantes -= meses;
        ServicoTrilha.Registrar(db, relogio, a.ClinicaId, contexto.UsuarioId == 0 ? null : contexto.UsuarioId, AcoesTrilha.DescontoAplicado,
            $"pagamento:{idp};desconto:{c.DescontoCentavos};valor:{c.ValorCentavos};restam:{d.Restantes}", ip);
        return true;
    }

    /// <summary>Refaz as contas de uma cobrança em aberto a partir do valor cheio: desconto, depois crédito (o
    /// que não couber volta para a clínica).</summary>
    private static void Abater(AssinaturaClinica a, Cobranca c, int cheio, int percentual)
    {
        c.DescontoCentavos = percentual == 0 ? 0 : ValorDoDesconto(cheio, percentual, c.Meses, c.DescontoMeses);
        var credito = Math.Min(c.CreditoAplicadoCentavos, Math.Max(0, cheio - c.DescontoCentavos - MinimoNoGateway));
        a.CreditoCentavos += c.CreditoAplicadoCentavos - credito;
        c.CreditoAplicadoCentavos = credito;
        c.ValorCentavos = cheio - c.DescontoCentavos - credito;
    }

    private async Task<int> PercentualDaCobrancaAsync(Cobranca c, CancellationToken ct) => c.DescontoId is not { } id ? 0
        : await db.DescontosDaClinica.IgnoreQueryFilters().Where(d => d.Id == id && d.ClinicaId == c.ClinicaId).Select(d => d.Percentual).FirstAsync(ct);

    /// <summary>Uma cobrança em aberto que não vai mais existir: o crédito e o desconto usados nela voltam.</summary>
    private async Task CancelarCobrancaAsync(AssinaturaClinica a, Cobranca c, CancellationToken ct)
    {
        c.Situacao = SituacaoCobranca.Cancelada;
        a.CreditoCentavos += c.CreditoAplicadoCentavos;
        if (c.DescontoId is { } id)
            (await db.DescontosDaClinica.IgnoreQueryFilters().FirstAsync(d => d.Id == id && d.ClinicaId == c.ClinicaId, ct)).Restantes += c.DescontoMeses;
    }

    // ==================================================================== operador
    public async Task<PreviaDeDesconto> PreviaDoDescontoAsync(long clinicaId, PedidoDePreviaDeDesconto pedido, CancellationToken ct)
    {
        var novo = new NovoDesconto(pedido.Percentual, pedido.Cobrancas, pedido.Motivo);
        var (d, a, plano, fuso) = await ConferirDescontoAsync(clinicaId, novo, false, ct);
        var ativos = await db.Profissionais.IgnoreQueryFilters().CountAsync(x => x.ClinicaId == clinicaId && x.Ativo, ct);
        var linhas = new List<string> { TextoDoDesconto(d, a, plano, ativos) };
        IReadOnlyList<PlanoDeSimulacao> opcoes = [];
        long? simulado = null;
        if (!plano.Cobravel)
        {
            // Sem preço no plano atual (piloto): as contas saem do plano pedido ou de um escolhido só para simular.
            var pedidoPendente = await PlanoPedidoAsync(clinicaId, ct);
            var alvo = pedidoPendente;
            if (alvo is null)
            {
                var aVenda = (await db.Planos.AsNoTracking().Where(p => p.Ativo && p.VisivelNaVenda).ToListAsync(ct))
                    .Where(p => p.AVenda).OrderBy(p => p.ValorMensalCentavos(ativos)).ThenBy(p => p.Id).ToList();
                opcoes = aVenda.Select(p => new PlanoDeSimulacao(p.Id, p.Nome, p.ValorMensalCentavos(ativos)!.Value)).ToList();
                alvo = pedido.PlanoParaSimular is { } id
                    ? aVenda.FirstOrDefault(p => p.Id == id) ?? throw new NaoEncontradoException("Plano não encontrado.")
                    : aVenda.FirstOrDefault();
            }
            if (alvo is not null)
            {
                simulado = alvo.Id;
                linhas.Add((pedidoPendente is null ? "Simulação" : "Pelo pedido pendente") + $": {NoPlano(d, alvo, ativos)}");
            }
        }
        if (ativos == 0) linhas.Add(SemProfissional + " O valor é o do plano, sem adicionais.");
        var restam = d.Restantes;
        foreach (var c in await AbertasSemDescontoAsync(clinicaId, ct))
        {
            var cheio = c.ValorCentavos + c.CreditoAplicadoCentavos;
            var meses = Math.Min(restam, c.Meses);
            var desconto = meses == 0 ? 0 : ValorDoDesconto(cheio, d.Percentual, c.Meses, meses);
            if (desconto == 0) continue;
            restam -= meses;
            var fica = cheio - desconto - Math.Min(c.CreditoAplicadoCentavos, Math.Max(0, cheio - desconto - MinimoNoGateway));
            linhas.Add($"A cobrança em aberto de {Valor(c.ValorCentavos)}"
                + (c.VenceEm is { } v ? $", que vence em {v.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}," : "") + $" já passa a {Valor(fica)}.");
        }
        linhas.Add("Cobranças avulsas, como a diferença ao subir de plano, não têm desconto.");
        if (!CobrancaLigada) linhas.Add("A cobrança está desligada no CareIn. O desconto fica guardado e entra quando ela for ligada.");
        return new PreviaDeDesconto(linhas, opcoes, simulado);
    }

    public async Task<DescontoDoOperadorDto> ConcederDescontoAsync(long clinicaId, NovoDesconto novo, string? ip, CancellationToken ct)
    {
        await using var transacao = await db.Database.BeginTransactionAsync(ct);
        var (d, a, plano, fuso) = await ConferirDescontoAsync(clinicaId, novo, true, ct);
        if (await DescontoVigenteAsync(clinicaId, ct) is { } usado)
        {
            usado.EncerradoEm = Agora;   // já gastou todas as cobranças: vira histórico
            await db.SaveChangesAsync(ct);
        }
        db.DescontosDaClinica.Add(d);
        ServicoTrilha.Registrar(db, relogio, clinicaId, null, AcoesTrilha.DescontoConcedido, $"percentual:{d.Percentual};cobrancas:{d.Total}", ip);
        await db.SaveChangesAsync(ct);

        // O gateway gera a cobrança semanas antes do vencimento: a que está em aberto já é a próxima.
        var mudou = false;
        foreach (var c in await AbertasSemDescontoAsync(clinicaId, ct))
        {
            try { mudou |= await AplicarDescontoAsync(a, c, d, ip, ct); }
            catch (RegraDeNegocioException) when (mudou)
            {
                // As anteriores já mudaram no gateway e precisam ficar gravadas; esta segue cheia.
                await db.Entry(c).ReloadAsync(ct);
                log.LogWarning("O desconto não entrou em uma das cobranças em aberto da assinatura {AssinaturaId}.", a.Id);
                break;
            }
        }
        await db.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);
        var ativos = await db.Profissionais.IgnoreQueryFilters().CountAsync(x => x.ClinicaId == clinicaId && x.Ativo, ct);
        return Dto(d, a, plano, ativos, fuso);
    }

    /// <summary>As próximas cobranças voltam ao valor cheio; as que já saíram com desconto ficam como estão.</summary>
    public async Task EncerrarDescontoAsync(long clinicaId, string? ip, CancellationToken ct)
    {
        await using var transacao = await db.Database.BeginTransactionAsync(ct);
        await AssinaturaTravadaAsync(clinicaId, ct);
        var d = await DescontoVigenteAsync(clinicaId, ct) ?? throw new NaoEncontradoException("A clínica não tem desconto em vigor.");
        d.EncerradoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, clinicaId, null, AcoesTrilha.DescontoEncerrado, $"percentual:{d.Percentual};restavam:{d.Restantes}", ip);
        await db.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);
    }

    public async Task<DescontoDoOperadorDto?> DescontoDaClinicaAsync(long clinicaId, CancellationToken ct)
    {
        if (await DescontoVigenteAsync(clinicaId, ct) is not { Restantes: > 0 } d) return null;
        var a = await db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking().FirstAsync(x => x.ClinicaId == clinicaId, ct);
        var plano = (await db.Planos.AsNoTracking().FirstAsync(p => p.Id == a.PlanoId, ct)).ComPrecosDe(a);
        var fuso = await db.Clinicas.IgnoreQueryFilters().Where(c => c.Id == clinicaId).Select(c => c.FusoHorario).FirstAsync(ct);
        var ativos = await db.Profissionais.IgnoreQueryFilters().CountAsync(x => x.ClinicaId == clinicaId && x.Ativo, ct);
        var dto = Dto(d, a, plano, ativos, fuso);
        return !plano.Cobravel && await PlanoPedidoAsync(clinicaId, ct) is { } pedido
            ? dto with { Texto = $"{dto.Texto} Pelo pedido pendente: {NoPlano(d, pedido, ativos)}" } : dto;
    }

    private async Task<Plano?> PlanoPedidoAsync(long clinicaId, CancellationToken ct)
    {
        var plano = await (from x in db.PedidosDePlano.IgnoreQueryFilters().AsNoTracking()
                           join p in db.Planos.AsNoTracking() on x.PlanoId equals p.Id
                           where x.ClinicaId == clinicaId && x.Situacao == SituacaoPedidoPlano.Pendente
                           select p).FirstOrDefaultAsync(ct);
        return plano is { Cobravel: true } ? plano : null;
    }

    /// <summary>"no plano Clínica, a mensalidade de R$ 249,00 sai por R$ 199,20 em 3 cobranças."</summary>
    private static string NoPlano(DescontoDaClinica d, Plano p, int ativos)
    {
        var cheio = p.ValorMensalCentavos(ativos)!.Value;
        return $"no plano {p.Nome}, a mensalidade de {Valor(cheio)} sai por {Valor(cheio - ValorDoDesconto(cheio, d.Percentual, 1, 1))} "
               + (d.Restantes == 1 ? "em 1 cobrança." : $"em {d.Restantes} cobranças.");
    }

    private DescontoDoOperadorDto Dto(DescontoDaClinica d, AssinaturaClinica a, Plano plano, int ativos, string fuso) =>
        new(d.Percentual, d.Total, d.Restantes, d.Motivo, Hora(d.CriadoEm, fuso)!,
            d.Restantes == 0 ? $"Desconto de {d.Percentual}% já aplicado na cobrança em aberto." : TextoDoDesconto(d, a, plano, ativos));

    /// <summary>A linha da assinatura travada: o webhook trava a mesma, então desconto e cobrança nova não se cruzam.</summary>
    private Task<AssinaturaClinica?> AssinaturaTravadaAsync(long clinicaId, CancellationToken ct) =>
        db.AssinaturasClinica.FromSqlInterpolated($"select * from assinaturas_clinica where clinica_id = {clinicaId} for update")
            .IgnoreQueryFilters().AsAsyncEnumerable().FirstOrDefaultAsync(ct).AsTask();

    private Task<List<Cobranca>> AbertasSemDescontoAsync(long clinicaId, CancellationToken ct) =>
        db.Cobrancas.IgnoreQueryFilters().Where(c => c.ClinicaId == clinicaId && c.Situacao == SituacaoCobranca.Pendente
                && c.DescontoId == null && c.IdNoGateway != null
                && (c.Tipo == TipoCobranca.Mensalidade || c.Tipo == TipoCobranca.ParcelaAnual || c.Tipo == TipoCobranca.Anuidade))
            .OrderBy(c => c.VenceEm).ThenBy(c => c.Id).ToListAsync(ct);

    private async Task<(DescontoDaClinica, AssinaturaClinica, Plano, string Fuso)> ConferirDescontoAsync(
        long clinicaId, NovoDesconto novo, bool travar, CancellationToken ct)
    {
        var fuso = await db.Clinicas.IgnoreQueryFilters().Where(c => c.Id == clinicaId).Select(c => c.FusoHorario).FirstOrDefaultAsync(ct)
                   ?? throw new NaoEncontradoException("Clínica não encontrada.");
        if (novo.Percentual is < 1 or > DescontoDaClinica.MaxPercentual)
            throw new RegraDeNegocioException($"O desconto vai de 1% a {DescontoDaClinica.MaxPercentual}%.");
        if (novo.Cobrancas is < 1 or > DescontoDaClinica.MaxCobrancas)
            throw new RegraDeNegocioException($"O número de cobranças vai de 1 a {DescontoDaClinica.MaxCobrancas}.");
        var motivo = (novo.Motivo ?? "").Trim();
        if (motivo.Length == 0) throw new RegraDeNegocioException("Informe o motivo do desconto.");
        if (motivo.Length > DescontoDaClinica.MaxMotivo) throw new RegraDeNegocioException($"O motivo vai até {DescontoDaClinica.MaxMotivo} caracteres.");
        var a = (travar ? await AssinaturaTravadaAsync(clinicaId, ct)
                    : await db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.ClinicaId == clinicaId, ct))
                ?? throw new RegraDeNegocioException("Defina o plano da clínica antes do desconto.", conflito: true);
        if (await db.DescontosDaClinica.IgnoreQueryFilters().AnyAsync(x => x.ClinicaId == clinicaId && x.EncerradoEm == null && x.Restantes > 0, ct))
            throw new RegraDeNegocioException("A clínica já tem um desconto em vigor. Encerre o atual antes de dar outro.", conflito: true);
        var plano = (await db.Planos.AsNoTracking().FirstAsync(p => p.Id == a.PlanoId, ct)).ComPrecosDe(a);
        return (new DescontoDaClinica
        {
            ClinicaId = clinicaId, Percentual = novo.Percentual, Total = novo.Cobrancas, Restantes = novo.Cobrancas,
            Motivo = motivo, CriadoEm = Agora
        }, a, plano, fuso);
    }

    /// <summary>O desconto em uma frase, com os valores, para o operador e para o dono.</summary>
    private static string TextoDoDesconto(DescontoDaClinica d, AssinaturaClinica a, Plano plano, int ativos)
    {
        var n = d.Restantes;
        if (a.AssinaturaNoGateway is null)
        {
            var quando = n == 1 ? "na primeira cobrança" : $"nas {n} primeiras cobranças";
            var valores = plano.Cobravel && plano.ValorMensalCentavos(ativos) is { } mensal
                ? $" A mensalidade sai por {Valor(mensal - ValorDoDesconto(mensal, d.Percentual, 1, 1))}, em vez de {Valor(mensal)}." : "";
            return $"Desconto de {d.Percentual}% {quando} do plano pago.{valores} No anual à vista, cada cobrança equivale a um mês do ano.";
        }
        var forma = a.Periodicidade == Periodicidade.AnualParcelado ? a.Periodicidade : FormaDepois(a);
        var cheio = ValorDaAssinatura(plano, forma, ativos);
        if (forma == Periodicidade.AnualAVista)
        {
            var meses = Math.Min(n, 12);
            var com = Valor(cheio - ValorDoDesconto(cheio, d.Percentual, 12, meses));
            return $"Desconto de {d.Percentual}% em {(meses == 12 ? "todo o ano" : meses == 1 ? "1 mês" : $"{meses} meses")} na próxima anuidade: {com}, em vez de {Valor(cheio)}.";
        }
        var valor = Valor(cheio - ValorDoDesconto(cheio, d.Percentual, 1, 1));
        return n == 1
            ? $"Desconto de {d.Percentual}% na próxima cobrança: {valor}, em vez de {Valor(cheio)}. Depois volta ao valor cheio."
            : $"Desconto de {d.Percentual}% nas próximas {n} cobranças: {valor} cada, em vez de {Valor(cheio)}. Depois volta ao valor cheio.";
    }
}
