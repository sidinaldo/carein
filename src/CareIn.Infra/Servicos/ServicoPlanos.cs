using System.Globalization;
using System.Security.Cryptography;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Planos;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CareIn.Infra.Servicos;

/// <summary>===================== PLANOS E COBRANÇA (FASE 4, BLOCO 5) =====================
///
/// Três públicos, três formas de chegar à clínica:
///   • operador (rota admin, sem tenant): clínica EXPLÍCITA, com `IgnoreQueryFilters`;
///   • dono (requisição autenticada): a clínica do contexto, pelo filtro;
///   • webhook do gateway (sem tenant): a cobrança, achada pela referência, diz de quem é.
///
/// ⚠️ O PREÇO SÓ SAI DO CATÁLOGO. A cobrança copia `planos.preco_mensal_centavos` no momento em que
/// nasce; o webhook só libera se o valor pago for EXATAMENTE essa cópia. Nenhuma rota aceita preço.
/// ⚠️ A COBRANÇA SÓ LIGA com `Cobranca:Ligada`, segredo do webhook e plano com preço definido.
/// ==========================================================================================</summary>
public sealed partial class ServicoPlanos(
    CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, OpcoesCobranca opcoes, OpcoesAsaas opcoesAsaas,
    IGatewayCobranca gateway, ILogger<ServicoPlanos> log, IDireitoWhatsappOficial direitoOficial) : IServicoPlanos
{
    public const string CobrancaDesligada =
        "A cobrança ainda não está ligada no CareIn. O plano da clínica segue como está.";
    public const string PlanoSemPreco =
        "O plano da clínica não tem cobrança: ele é gratuito ou ainda não tem preço definido.";

    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;
    private bool CobrancaLigada => opcoes.Ligada && !string.IsNullOrEmpty(opcoes.SegredoWebhook);

    // ==================================================================== catálogo (operador)
    public async Task<IReadOnlyList<PlanoDto>> ListarPlanosAsync(CancellationToken ct)
    {
        var uso = await db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking()
            .GroupBy(a => a.PlanoId).Select(g => new { g.Key, Total = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        var planos = await db.Planos.AsNoTracking().OrderBy(p => p.Gratuito ? 0 : 1).ThenBy(p => p.Nome).ToListAsync(ct);
        return planos.Select(p => Dto(p, uso.GetValueOrDefault(p.Id))).ToList();
    }

    public async Task<PlanoDto> CriarPlanoAsync(DadosPlano dados, CancellationToken ct)
    {
        var codigo = Codigo(dados.Codigo);
        if (await db.Planos.AnyAsync(p => p.Codigo == codigo, ct))
            throw new RegraDeNegocioException("Já existe um plano com este código.", conflito: true);
        var plano = new Plano { Codigo = codigo, CriadoEm = Agora };
        Preencher(plano, dados);
        db.Planos.Add(plano);
        await db.SaveChangesAsync(ct);
        return Dto(plano, 0);
    }

    /// <summary>O plano é AO VIVO: mudar recurso ou limite muda todas as clínicas nele (quem passa a usar
    /// mais do que o plano dá pede confirmação). Mudar o PREÇO vale só para quem assinar depois.</summary>
    public async Task<PlanoDto> AlterarPlanoAsync(long planoId, DadosPlano dados, CancellationToken ct)
    {
        var plano = await db.Planos.FirstOrDefaultAsync(p => p.Id == planoId, ct)
                    ?? throw new NaoEncontradoException("Plano não encontrado.");
        ConferirPiloto(plano, dados);
        var antes = await db.Planos.AsNoTracking().FirstAsync(p => p.Id == planoId, ct);
        Preencher(plano, dados);
        var nele = await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.PlanoId == planoId).Select(a => a.ClinicaId).ToListAsync(ct);
        ExigirConfirmacao(PassamDoPlano(await UsosAsync(nele, ct), antes, plano), dados.ConfirmarExcedente);
        await db.SaveChangesAsync(ct);
        return Dto(plano, nele.Count);
    }

    private void Preencher(Plano plano, DadosPlano d)
    {
        plano.Nome = Validacao.Nome(d.Nome, "nome do plano");
        if (plano.Nome.Length > Plano.MaxNome) throw new RegraDeNegocioException($"O nome vai até {Plano.MaxNome} caracteres.");
        var descricao = string.IsNullOrWhiteSpace(d.Descricao) ? null : d.Descricao.Trim();
        if (descricao is { Length: > Plano.MaxDescricao })
            throw new RegraDeNegocioException($"A descrição vai até {Plano.MaxDescricao} caracteres.");
        if (d.Gratuito && d.PrecoMensalCentavos is not null)
            throw new RegraDeNegocioException("Plano gratuito não tem preço.");
        if (d.PrecoMensalCentavos is <= 0)
            throw new RegraDeNegocioException("O preço é maior que zero, ou fica em branco até ser definido.");
        if (d.LimiteConexoes < 1 || d.LimiteConexoes > Clinica.LimiteConexoesMaximo)
            throw new RegraDeNegocioException($"O limite vai de 1 a {Clinica.LimiteConexoesMaximo} números.");
        plano.Descricao = descricao;
        plano.Gratuito = d.Gratuito;
        plano.PrecoMensalCentavos = d.PrecoMensalCentavos;
        plano.WhatsappOficial = d.WhatsappOficial;
        if (d.LimiteProfissionais is < 1 or > Plano.LimiteProfissionaisMaximo)
            throw new RegraDeNegocioException($"O limite de profissionais vai de 1 a {Plano.LimiteProfissionaisMaximo}, ou fica em branco (sem limite).");
        if (d.ProfissionaisIncluidos is < 1 or > Plano.LimiteProfissionaisMaximo)
            throw new RegraDeNegocioException("Profissionais incluídos vai de 1 em diante, ou fica em branco.");
        if (d.PrecoProfissionalAdicionalCentavos is { } adicional && (adicional <= 0 || d.ProfissionaisIncluidos is null))
            throw new RegraDeNegocioException("O preço do profissional adicional é maior que zero e precisa de quantos profissionais estão incluídos.");
        if (d.LimiteProfissionais is { } teto && d.ProfissionaisIncluidos is { } inc && teto < inc)
            throw new RegraDeNegocioException("O teto de profissionais não pode ser menor que os incluídos.");
        if (d.PrecoAnualParcelaCentavos is { } anual && (anual <= 0 || d.Gratuito))
            throw new RegraDeNegocioException("A parcela do anual é maior que zero, e plano gratuito não tem anual.");
        plano.LimiteConexoes = d.LimiteConexoes;
        plano.LimiteProfissionais = d.LimiteProfissionais;
        plano.ProfissionaisIncluidos = d.ProfissionaisIncluidos;
        plano.PrecoProfissionalAdicionalCentavos = d.PrecoProfissionalAdicionalCentavos;
        plano.PrecoAnualParcelaCentavos = d.PrecoAnualParcelaCentavos;
        if (d.PrecoAnualProfissionalAdicionalCentavos is { } aa && (aa <= 0 || d.PrecoAnualParcelaCentavos is null || d.ProfissionaisIncluidos is null))
            throw new RegraDeNegocioException("O adicional do anual é maior que zero e precisa do anual e dos profissionais incluídos.");
        plano.PrecoAnualProfissionalAdicionalCentavos = d.PrecoAnualProfissionalAdicionalCentavos;
        plano.Ativo = d.Ativo;
        plano.VisivelNaVenda = d.VisivelNaVenda;
        plano.AtualizadoEm = Agora;
    }

    private static string Codigo(string? codigo)
    {
        var c = (codigo ?? "").Trim().ToLowerInvariant();
        if (c.Length is 0 or > Plano.MaxCodigo || !System.Text.RegularExpressions.Regex.IsMatch(c, "^[a-z0-9]+(-[a-z0-9]+)*$"))
            throw new RegraDeNegocioException("O código usa letras minúsculas, números e hífen (ex.: essencial).");
        return c;
    }

    private static PlanoDto Dto(Plano p, int clinicas) =>
        new(p.Id, p.Codigo, p.Nome, p.Descricao, p.Gratuito, p.PrecoMensalCentavos, p.WhatsappOficial, p.LimiteConexoes, p.Ativo, clinicas, p.LimiteProfissionais,
            p.ProfissionaisIncluidos, p.PrecoProfissionalAdicionalCentavos, p.PrecoAnualParcelaCentavos, p.PrecoAnualProfissionalAdicionalCentavos, p.VisivelNaVenda);

    // ==================================================================== plano da clínica (operador)
    public async Task<PlanoDaClinicaResumo> DefinirPlanoDaClinicaAsync(
        long clinicaId, DefinicaoPlanoDaClinica definicao, string? ip, CancellationToken ct)
    {
        var (clinica, plano, assinatura, pilotoAte) = await ConferirDefinicaoAsync(clinicaId, definicao, ct);
        var atual = assinatura is null ? null : await db.Planos.AsNoTracking().FirstAsync(p => p.Id == assinatura.PlanoId, ct);
        ExigirConfirmacao(PassamDoPlano(await UsosAsync([clinicaId], ct), atual, plano), definicao.ConfirmarExcedente);

        var agora = Agora;
        if (assinatura is null)
        {
            assinatura = new AssinaturaClinica { ClinicaId = clinicaId, CriadoEm = agora };
            db.AssinaturasClinica.Add(assinatura);
        }
        var antes = assinatura.PlanoId;
        // Trocar de plano encerra o que a clínica tinha no gateway (ela assina de novo no plano novo, no
        // preço novo). O que já foi pago continua valendo até `pago_ate`.
        if (antes != 0 && antes != plano.Id) await EncerrarNoGatewayAsync(assinatura, ct);
        assinatura.PlanoId = plano.Id;
        assinatura.AtualizadoEm = agora;
        if (plano.Gratuito)
        {
            assinatura.Situacao = SituacaoAssinatura.Piloto;
            assinatura.PilotoAte = pilotoAte;
        }
        else
        {
            // Plano pago: vale o que foi PAGO. Sem pagamento conferido, `pago_ate` fica como está
            // (nulo = ainda não pagou), e o envio automático para até o webhook liberar.
            assinatura.Situacao = SituacaoAssinatura.Ativa;
            assinatura.PilotoAte = null;
        }

        ServicoTrilha.Registrar(db, relogio, clinicaId, null, AcoesTrilha.PlanoDaClinicaAlterado,
            $"plano:{(antes == 0 ? "-" : antes.ToString(CultureInfo.InvariantCulture))}->{plano.Codigo}"
            + (pilotoAte is null ? "" : $";ate:{definicao.PilotoAte!.Trim()}"), ip);
        await AtenderPedidoAsync(clinicaId, plano.Id, ct);
        await db.SaveChangesAsync(ct);
        return Resumo(assinatura, plano, clinica.FusoHorario);
    }

    /// <summary>Encerra TUDO que cobraria a clínica pelo plano anterior: a assinatura em curso, a que está
    /// agendada para o próximo período, a troca de plano agendada e as cobranças em aberto. O crédito fica
    /// com a clínica e abate a primeira cobrança do plano novo. O acerto de um anual já cancelado é dívida
    /// de antes, e continua em aberto. Roda no operador (sem clínica no contexto): busca explícita.</summary>
    private async Task EncerrarNoGatewayAsync(AssinaturaClinica a, CancellationToken ct)
    {
        if (a.AssinaturaNoGateway is { } atual) await gateway.CancelarAssinaturaAsync(atual, ct);
        if (a.ProximaAssinaturaNoGateway is { } proxima) await gateway.CancelarAssinaturaAsync(proxima, ct);
        var abertas = await db.Cobrancas.IgnoreQueryFilters()
            .Where(c => c.ClinicaId == a.ClinicaId && c.Situacao == SituacaoCobranca.Pendente && c.Tipo != TipoCobranca.AcertoDesconto)
            .ToListAsync(ct);
        foreach (var c in abertas)
        {
            // As da assinatura saem junto com ela no gateway; a avulsa precisa ser removida.
            if (c.Tipo is TipoCobranca.AdicionalAnual or TipoCobranca.DiferencaPlano && c.IdNoGateway is { } idp)
                await gateway.RemoverPagamentoAsync(idp, ct);
            await CancelarCobrancaAsync(a, c, ct);
        }
        a.AssinaturaNoGateway = null;
        a.ValorContratadoCentavos = null;
        a.ContratarPrecos(null);
        a.Periodicidade = Periodicidade.Mensal;
        a.CicloInicio = null;
        a.RenovacaoCancelada = false;
        a.ProximaAssinaturaNoGateway = null;
        a.ProximoValorCentavos = null;
        a.ProximaPeriodicidade = null;
        a.PlanoAgendadoId = null;
        a.PlanoAgendadoEm = null;
    }

    public async Task<IReadOnlyDictionary<long, PlanoDaClinicaResumo>> ResumosAsync(
        IReadOnlyCollection<long> clinicaIds, CancellationToken ct)
    {
        var linhas = await (
                from a in db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking()
                join p in db.Planos.AsNoTracking() on a.PlanoId equals p.Id
                join c in db.Clinicas.IgnoreQueryFilters().AsNoTracking() on a.ClinicaId equals c.Id
                where clinicaIds.Contains(a.ClinicaId)
                select new { a, p, c.FusoHorario })
            .ToListAsync(ct);
        return linhas.ToDictionary(x => x.a.ClinicaId, x => Resumo(x.a, x.p, x.FusoHorario));
    }

    private PlanoDaClinicaResumo Resumo(AssinaturaClinica a, Plano p, string fuso)
    {
        var agora = Agora;
        var estado = VigenciaDoPlano.Estado(a, agora);
        var vence = VigenciaDoPlano.VenceEm(a);
        // A data mostrada é o ÚLTIMO dia que vale (o instante de fim é a meia-noite seguinte).
        var venceLocal = vence is { } v
            ? HorarioDaClinica.ParaLocal(v, fuso).AddTicks(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
        var avisar = estado is not (EstadoDoPlano.Piloto or EstadoDoPlano.EmDia)
                     || (vence is { } fim && fim - agora <= VigenciaDoPlano.AvisoAntes);
        return new PlanoDaClinicaResumo(p.Nome, p.Codigo, p.Gratuito, VigenciaDoPlano.Texto(estado), venceLocal,
            VigenciaDoPlano.EnviaAutomatico(estado), avisar);
    }

    // ==================================================================== tela da clínica (dono)
    public async Task<PlanoDaClinicaDto> DaClinicaAsync(CancellationToken ct)
    {
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        var resumo = Resumo(assinatura, plano, fuso);
        var aviso = Aviso(resumo);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        string? Dia(DateTime? utc) => utc is { } u ? HorarioDaClinica.ParaLocal(u, fuso).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

        var agendado = assinatura.PlanoAgendadoId is { } idAg
            ? await db.Planos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == idAg, ct) : null;
        var formaDepois = FormaDepois(assinatura);
        int? valorAgendado = agendado is not null && (formaDepois == Periodicidade.Mensal || agendado.PrecoAnualParcelaCentavos is not null)
            ? ValorDaAssinatura(agendado, formaDepois, ativos) : null;

        string? cicloFim = null;
        string? trocaEm = null;
        if (assinatura.AssinaturaNoGateway is not null && assinatura.ProximaAssinaturaNoGateway is not null)
            trocaEm = assinatura.Periodicidade != Periodicidade.Mensal && assinatura.CicloInicio is { } ini
                ? UltimoDiaDoCiclo(ini, fuso).AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : Dia(assinatura.PagoAte);
        if (assinatura.Periodicidade != Periodicidade.Mensal && assinatura.CicloInicio is { } inicio && assinatura.AssinaturaNoGateway is not null)
        {
            cicloFim = UltimoDiaDoCiclo(inicio, fuso).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var renovacao = await ValorDaRenovacaoAsync(assinatura, plano, agendado, ativos, ct);
            var (texto, avisar) = AvisoDeRenovacao(assinatura, inicio.AddMonths(12), DataBr(cicloFim)!, DataBr(trocaEm), renovacao);
            if (texto is not null)
            {
                aviso = texto;
                resumo = resumo with { Avisar = resumo.Avisar || avisar };
            }
        }
        if (aviso is null && agendado is not null && valorAgendado is { } va)
            aviso = $"A partir de {DataBr(Dia(assinatura.PlanoAgendadoEm))}, o plano passa a ser {agendado.Nome}: {Valor(va)} {PorForma(formaDepois)}.";
        if (aviso is null && assinatura.Periodicidade == Periodicidade.Mensal && assinatura.ProximaPeriodicidade is { } prox
            && assinatura.ProximoValorCentavos is { } pv)
            aviso = $"A partir de {DataBr(trocaEm)}, a clínica passa para o {Descricao(prox)}: {Valor(pv)} {PorForma(prox)}.";

        var cobrancas = await db.Cobrancas.AsNoTracking().Where(c => c.Tipo != TipoCobranca.CreditoAdicional && c.ValorCentavos > 0)
            .OrderByDescending(c => c.CriadaEm).Take(12).ToListAsync(ct);
        var desconto = await db.DescontosDaClinica.AsNoTracking().FirstOrDefaultAsync(d => d.EncerradoEm == null && d.Restantes > 0, ct);
        return new PlanoDaClinicaDto(resumo, plano.Descricao, plano.PrecoMensalCentavos, plano.WhatsappOficial,
            plano.LimiteConexoes, CobrancaLigada && plano.Cobravel && assinatura.AssinaturaNoGateway is null, aviso,
            cobrancas.Select(c => Dto(c, fuso)).ToList(),
            assinatura.DocumentoCobranca is { } doc ? DocumentoFiscal.Formatar(doc) : null,
            assinatura.AssinaturaNoGateway is not null, plano.LimiteProfissionais, ativos, plano.ProfissionaisIncluidos,
            plano.PrecoProfissionalAdicionalCentavos, plano.PrecoAnualParcelaCentavos, plano.ValorMensalCentavos(ativos),
            assinatura.ValorContratadoCentavos, plano.PrecoAnualProfissionalAdicionalCentavos, plano.ValorParcelaAnualCentavos(ativos),
            TextosPlanos.Periodicidade.Texto(assinatura.Periodicidade), 12 * plano.ValorParcelaAnualCentavos(ativos),
            plano.Id, cicloFim, assinatura.RenovacaoCancelada,
            assinatura.ProximaPeriodicidade == Periodicidade.Mensal && assinatura.Periodicidade != Periodicidade.Mensal ? trocaEm : null,
            assinatura.CreditoCentavos,
            assinatura.ProximaPeriodicidade is { } pp ? TextosPlanos.Periodicidade.Texto(pp) : null, trocaEm,
            assinatura.ProximoValorCentavos,
            agendado?.Nome, Dia(assinatura.PlanoAgendadoEm), valorAgendado,
            await UsoAsync(resumo, ct), desconto is null ? null : TextoDoDesconto(desconto, assinatura, plano, ativos));
    }

    public const string LembretesSaindo = "Lembretes, ofertas da lista de espera e respostas automáticas estão liberados pelo plano e ligados na clínica.";
    public const string LembretesDesligados = "O plano permite, mas os lembretes estão desligados na clínica. Ligue em Clínica › Lembretes.";
    public const string LembretesParados = "Bloqueados pelo plano: lembretes, ofertas da lista de espera e respostas automáticas não saem até regularizar.";

    /// <summary>O uso da clínica frente ao plano: números, oficial, lembretes (plano E configuração da
    /// clínica, para a tela não dizer "saindo" com os lembretes desligados) e o que acontece no fim do piloto.</summary>
    private async Task<UsoDoPlanoDto> UsoAsync(PlanoDaClinicaResumo resumo, CancellationToken ct)
    {
        var conexoes = await db.Conexoes.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct);
        var numeros = conexoes.Count;
        var oficiais = conexoes.Count(c => c.Canal == CanalWhatsapp.CloudApi);
        var limite = await LeituraDoPlano.LimiteConexoesAsync(db, contexto.ClinicaId, ct);
        var liberado = await direitoOficial.LiberadoAsync(contexto.ClinicaId, ct);
        var cfg = await ServicoLembretes.ConfiguracaoAsync(db, ct);

        // O estado EFETIVO, da mesma fonte da Conexão e dos Lembretes: o cartão não diz "Ligado" quando
        // o número caiu ou o modelo ainda não vale.
        var (oficialSituacao, oficialTexto) = Oficial(conexoes, liberado);
        var envio = await ServicoLembretes.SituacaoAsync(db, contexto.ClinicaId, cfg, conexoes, liberado, relogio.GetUtcNow().UtcDateTime, ct);
        var (lembretes, lembretesTexto) = !resumo.EnviaAutomatico ? ("parados", LembretesParados)
            : envio.Codigo == SituacaoDoEnvio.Desligado ? ("desligados", LembretesDesligados)
            : envio.Codigo == SituacaoDoEnvio.NaoEnvia ? ("nao_enviando", $"Liberados pelo plano e ligados na clínica, mas nada sai agora: {envio.Causa}.")
            : envio.Codigo == SituacaoDoEnvio.Limitado
                ? ("limitados", $"Liberados pelo plano e ligados na clínica, mas nem todos saem: {envio.Causa}.")
                : ("saindo", LembretesSaindo);
        var aoAcabar = resumo.Estado switch
        {
            "piloto" when resumo.VenceEm is not null =>
                $"Quando o piloto terminar, em {DataBr(resumo.VenceEm)}, lembretes, ofertas da lista de espera e respostas automáticas param. A agenda, as conversas e o prontuário continuam, e nada se apaga.",
            "piloto" =>
                "O piloto ainda não tem data para terminar. Quando terminar, só as mensagens automáticas param; a agenda, as conversas e o prontuário continuam, e nada se apaga.",
            _ => null
        };
        return new UsoDoPlanoDto(numeros, limite, oficiais, liberado, oficialTexto, lembretes, lembretesTexto, aoAcabar,
            oficialSituacao, resumo.EnviaAutomatico ? envio : null);
    }

    /// <summary>O cartão "WhatsApp oficial": o pior dos números oficiais manda, porque é ele que a clínica tem de resolver.</summary>
    private static (SituacaoEnvioDto Situacao, string Texto) Oficial(IReadOnlyList<Conexao> conexoes, bool liberado)
    {
        var oficiais = conexoes.Where(c => c.Canal == CanalWhatsapp.CloudApi)
            .Select(c => (c.Nome, Leitura: SituacaoDoNumero.De(c, liberado))).ToList();
        if (!liberado)
            return (new("desligado", SituacaoNaMeta.TomNeutro, "Desligado", "Desligado", null, null, null),
                "Desligado: o WhatsApp oficial não faz parte do seu plano. Para usar, escolha um plano que inclua o oficial.");
        if (oficiais.Count == 0)
            return (new("liberado", SituacaoDoNumero.TomInfo, "Liberado", "Liberado", null, "Conectar o número oficial", "/conexoes"),
                "Liberado pelo plano. Nenhum número oficial conectado ainda.");

        var parados = oficiais.Where(o => o.Leitura.Envio == EnvioDoNumero.Nenhum).ToList();
        var limitados = oficiais.Where(o => o.Leitura.Envio == EnvioDoNumero.Limitado).ToList();
        if (parados.Count + limitados.Count == 0)
            return (new(SituacaoDoEnvio.Enviando, SituacaoNaMeta.TomOk, "Ligado", "Ligado", null, null, null),
                oficiais.Count == 1 ? "1 número oficial conectado." : $"{oficiais.Count} números oficiais conectados.");

        var (nome, pior) = parados.Count > 0 ? parados[0] : limitados[0];
        var todos = parados.Count == oficiais.Count;
        var texto = todos ? $"Ligado, mas não enviando: {pior.Causa}"
            : parados.Count > 0 ? $"Ligado, mas {parados.Count} de {oficiais.Count} números não enviam"
            : $"Ligado, com envio limitado: {pior.Causa}";
        return (new(todos ? SituacaoDoEnvio.NaoEnvia : SituacaoDoEnvio.Limitado, todos ? SituacaoNaMeta.TomPerigo : SituacaoNaMeta.TomAtencao,
                texto, texto, pior.Causa, pior.Codigo is "reconectar" or "desconectado" or "desligado_na_meta" ? "Reconectar o número" : "Ver o número", "/conexoes"),
            $"{nome}: {pior.Explicacao ?? pior.Causa}");
    }

    private static string Valor(int centavos) => (centavos / 100m).ToString("C", CultureInfo.GetCultureInfo("pt-BR"));
    private static string PorForma(Periodicidade p) => p switch
    {
        Periodicidade.AnualParcelado => "por parcela, em 12x",
        Periodicidade.AnualAVista => "à vista, pelo ano",
        _ => "por mês"
    };

    /// <summary>A renovação do anual: o valor do ano novo (com o plano agendado, se houver, e os
    /// profissionais de hoje), o do ano em curso e o porquê da diferença.</summary>
    private sealed record Renovacao(int Valor, int? Antes, string? Motivo, int Credito, int Desconto);

    private async Task<Renovacao> ValorDaRenovacaoAsync(AssinaturaClinica a, Plano plano, Plano? agendado, int ativos, CancellationToken ct)
    {
        var alvo = agendado ?? plano;
        var valor = ValorDaAssinatura(alvo, a.Periodicidade, ativos);
        var primeira = await db.Cobrancas.AsNoTracking()
            .Where(c => c.AssinaturaId == a.Id && c.Ciclo == a.Ciclo && c.Situacao == SituacaoCobranca.Paga
                        && (c.Tipo == TipoCobranca.Anuidade || c.Tipo == TipoCobranca.ParcelaAnual))
            .OrderBy(c => c.Id).Select(c => new { c.ValorCentavos, c.CreditoAplicadoCentavos, c.DescontoCentavos, c.Adicionais, c.PlanoId })
            .FirstOrDefaultAsync(ct);
        int? antes = primeira is null ? null : primeira.ValorCentavos + primeira.CreditoAplicadoCentavos + primeira.DescontoCentavos;
        string? motivo = antes is null || antes == valor ? null
            : agendado is not null ? $"plano {agendado.Nome} agendado"
            : primeira!.Adicionais != plano.Adicionais(ativos) ? "mudou o número de profissionais adicionais"
            : "mudou o preço do plano";
        var aVista = a.Periodicidade == Periodicidade.AnualAVista;
        var d = !aVista ? null : await db.DescontosDaClinica.AsNoTracking().FirstOrDefaultAsync(x => x.EncerradoEm == null && x.Restantes > 0, ct);
        var desconto = d is null ? 0 : ValorDoDesconto(valor, d.Percentual, 12, Math.Min(12, d.Restantes));
        var credito = aVista ? Math.Min(a.CreditoCentavos, Math.Max(0, valor - desconto - MinimoNoGateway)) : 0;
        return new Renovacao(valor, antes, motivo, credito, desconto);
    }

    /// <summary>Dias antes da renovação do anual em que o aviso aparece (e o aviso de "última semana").</summary>
    public static readonly TimeSpan AvisoRenovacao = TimeSpan.FromDays(30);
    public static readonly TimeSpan AvisoRenovacaoUrgente = TimeSpan.FromDays(7);

    /// <summary>O anual renova sozinho por mais 12 meses: aviso a partir de 30 dias antes, reforçado nos
    /// últimos 7, sempre com o valor da renovação (e o de antes, quando mudou). Quem pediu para não
    /// renovar (ou para passar ao mensal) vê isso no lugar.</summary>
    private (string? Texto, bool Avisar) AvisoDeRenovacao(AssinaturaClinica a, DateTime fimUtc, string fim, string? trocaEm, Renovacao r)
    {
        var falta = fimUtc - Agora;
        if (falta > AvisoRenovacao || falta < TimeSpan.Zero) return (null, false);
        if (a.ProximaAssinaturaNoGateway is not null)
            return ($"O plano anual termina em {fim} e passa para o mensal em {trocaEm}"
                    + (a.ProximoValorCentavos is { } pv ? $", por {Valor(pv)} por mês." : "."), true);
        if (a.RenovacaoCancelada)
            return ($"O plano anual termina em {fim} e não será renovado. Depois disso, lembretes e mensagens automáticas param; nada é apagado.", true);
        var dias = Math.Max(1, (int)Math.Ceiling(falta.TotalDays));
        var valor = a.Periodicidade == Periodicidade.AnualAVista ? $"{Valor(r.Valor)} à vista" : $"12x de {Valor(r.Valor)}";
        var mudou = r.Motivo is null ? "" : $" O valor mudou: no ano atual foi {(a.Periodicidade == Periodicidade.AnualAVista ? Valor(r.Antes!.Value) : "12x de " + Valor(r.Antes!.Value))} ({r.Motivo}).";
        var credito = (r.Desconto > 0 ? $" O desconto de {Valor(r.Desconto)} é abatido." : "") + (r.Credito > 0 ? $" O crédito de {Valor(r.Credito)} é abatido." : "");
        return falta <= AvisoRenovacaoUrgente
            ? ($"Faltam {dias} dia(s): o plano anual renova sozinho por mais 12 meses após {fim}, por {valor}.{mudou}{credito} Para não renovar, cancele a renovação antes.", true)
            : ($"O plano anual renova sozinho por mais 12 meses após {fim}, por {valor}.{mudou}{credito} Se não quiser renovar, cancele a renovação até lá.", true);
    }

    public const string SemDocumento = "Informe o CNPJ ou CPF de quem paga antes de assinar.";

    public async Task<PlanoDaClinicaDto> DefinirDocumentoCobrancaAsync(string? documento, string? ip, CancellationToken ct)
    {
        var doc = DocumentoFiscal.Normalizar(documento) ?? throw new RegraDeNegocioException("CNPJ ou CPF inválido.");
        var assinatura = await db.AssinaturasClinica.FirstOrDefaultAsync(ct)
                         ?? throw new NaoEncontradoException("A clínica ainda não tem plano. Fale com o CareIn.");
        if (assinatura.AssinaturaNoGateway is not null && assinatura.DocumentoCobranca != doc)
            throw new RegraDeNegocioException("A assinatura já está no Asaas com este documento. Para trocar, fale com o CareIn.", conflito: true);
        if (assinatura.DocumentoCobranca != doc)
        {
            assinatura.DocumentoCobranca = doc;
            assinatura.ClienteNoGateway = null;   // outro pagador = outro cliente no Asaas
            assinatura.AtualizadoEm = Agora;
            await db.SaveChangesAsync(ct);
        }
        return await DaClinicaAsync(ct);
    }

    private static string? Aviso(PlanoDaClinicaResumo r) => r.Estado switch
    {
        "piloto" when r.Avisar => $"O piloto termina em {DataBr(r.VenceEm)}. Depois disso, lembretes e mensagens automáticas param; a agenda, as conversas e o prontuário continuam.",
        "piloto_vencido" => "O piloto terminou. Lembretes, ofertas da lista de espera e respostas automáticas pararam; a agenda, as conversas e o prontuário continuam. Para seguir, peça um plano no menu Plano.",
        "em_dia" when r.Avisar => $"O plano vale até {DataBr(r.VenceEm)}.",
        "em_atraso" => "O pagamento do plano está atrasado. Em poucos dias as mensagens automáticas param.",
        "vencido" => "O plano está vencido: lembretes e mensagens automáticas pararam. A agenda, as conversas e o prontuário continuam.",
        "cancelado" => "O plano da clínica está cancelado: mensagens automáticas não saem.",
        _ => null
    };

    private static string? DataBr(string? iso) =>
        iso is { Length: 10 } ? $"{iso[8..10]}/{iso[5..7]}/{iso[..4]}" : iso;

    /// <summary>O dono assina o plano pago: UMA assinatura no gateway, no valor do catálogo calculado
    /// pelo servidor (cópia guardada em `valor_contratado_centavos`). Mensal; anual em 12x (assinatura
    /// mensal no preço da parcela do anual); ou anual à vista (assinatura anual, 12 parcelas de uma vez).
    /// Repetir o pedido devolve o que já existe.</summary>
    public async Task<CobrancaDto?> AssinarAsync(string? ip, CancellationToken ct, string? periodicidade = null)
    {
        if (!CobrancaLigada) throw new RegraDeNegocioException(CobrancaDesligada, conflito: true);
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        if (!plano.Cobravel) throw new RegraDeNegocioException(PlanoSemPreco, conflito: true);
        if (assinatura.DocumentoCobranca is null) throw new RegraDeNegocioException(SemDocumento, conflito: true);
        var tipo = string.IsNullOrWhiteSpace(periodicidade) ? Periodicidade.Mensal
            : TextosPlanos.Periodicidade.DoTexto(periodicidade.Trim()) ?? throw new RegraDeNegocioException("Periodicidade inválida.");
        if (tipo != Periodicidade.Mensal && plano.PrecoAnualParcelaCentavos is null)
            throw new RegraDeNegocioException("Este plano não tem anual.", conflito: true);

        if (assinatura.AssinaturaNoGateway is not null) return await PendenteAsync(fuso, ct);

        var clinica = await db.Clinicas.AsNoTracking().Select(c => new { c.Nome, c.EmailContato, c.FusoHorario }).FirstAsync(ct);
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(Agora, clinica.FusoHorario));
        var referencia = $"clinica-{assinatura.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}";
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        var valor = ValorDaAssinatura(plano, tipo, ativos);
        var noGateway = await gateway.AssinarAsync(
            new ClienteDeCobranca(assinatura.ClinicaId, clinica.Nome, assinatura.DocumentoCobranca, clinica.EmailContato, assinatura.ClienteNoGateway),
            referencia, valor, $"CareIn · plano {plano.Nome} ({Descricao(tipo)})", hoje.AddDays(Math.Max(1, opcoesAsaas.DiasParaVencer)), ct,
            anual: tipo == Periodicidade.AnualAVista);

        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        linha.ClienteNoGateway = noGateway.IdCliente;
        linha.AssinaturaNoGateway = noGateway.IdAssinatura;
        linha.ValorContratadoCentavos = valor;
        linha.ContratarPrecos(plano);
        linha.Periodicidade = tipo;
        linha.CicloInicio = null;
        linha.AdicionaisContratados = plano.Adicionais(ativos);
        linha.AdicionaisPagosNoCiclo = 0;
        linha.RenovacaoCancelada = false;
        linha.ProximaAssinaturaNoGateway = null;
        linha.ProximoValorCentavos = null;
        linha.ProximaPeriodicidade = null;
        linha.PlanoAgendadoId = null;
        linha.PlanoAgendadoEm = null;
        linha.AtualizadoEm = Agora;
        if (noGateway.Primeira is { } m)
            await AplicarAbatimentosAsync(linha, RegistrarMensalidade(linha, plano, m), ip, ct);   // desconto e crédito que sobrou do plano anterior
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaCriada,
            $"assinatura:{noGateway.IdAssinatura};valor:{valor};periodicidade:{TextosPlanos.Periodicidade.Texto(tipo)}", ip);
        await db.SaveChangesAsync(ct);
        return await PendenteAsync(fuso, ct);
    }

    /// <summary>O valor de UMA cobrança da assinatura: a mensalidade, a parcela do anual, ou o ano à vista.</summary>
    public static int ValorDaAssinatura(Plano plano, Periodicidade tipo, int ativos) => tipo switch
    {
        Periodicidade.AnualParcelado => plano.ValorParcelaAnualCentavos(ativos)!.Value,
        Periodicidade.AnualAVista => 12 * plano.ValorParcelaAnualCentavos(ativos)!.Value,
        _ => plano.ValorMensalCentavos(ativos)!.Value
    };

    private static string Descricao(Periodicidade p) => p switch
    {
        Periodicidade.AnualParcelado => "anual em 12x",
        Periodicidade.AnualAVista => "anual à vista",
        _ => "mensal"
    };

    /// <summary>Profissional ativo entrou ou saiu. Mensal e anual em 12x: a assinatura passa a cobrar o
    /// valor novo (e as cobranças em aberto). Anual à vista (ano já pago): quem ENTRA paga o adicional do
    /// anual (R$ 25/mês) dos meses que faltam, contando o mês em que entrou, numa cobrança avulsa (abatido
    /// do crédito, se houver); quem SAI gera crédito dos meses que faltam, sem contar o mês em curso (mês
    /// começado conta como usado). O valor do próximo ano passa a contar com quem está ativo.</summary>
    public async Task AjustarValorAsync(CancellationToken ct)
    {
        if (!CobrancaLigada) return;
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not { } id) return;
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        var adicionais = plano.Adicionais(ativos);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        var agora = Agora;

        if (linha.Periodicidade == Periodicidade.AnualAVista && linha.CicloInicio is { } inicio && plano.AdicionalAnualCentavos > 0
            && adicionais != linha.AdicionaisPagosNoCiclo)
        {
            var mes = AcertoDoAnual.MesDoCiclo(inicio, agora);
            if (adicionais > linha.AdicionaisPagosNoCiclo)
            {
                // Quem saiu NESTE mês já deixou o mês pago (o crédito começa no mês seguinte): entrar de novo
                // no mesmo mês paga a partir do mês seguinte, para o mês não ser cobrado duas vezes.
                var doCiclo = await db.Cobrancas.AsNoTracking()
                    .Where(c => c.AssinaturaId == linha.Id && c.Ciclo == linha.Ciclo && c.MesDoCiclo == mes + 1
                                && (c.Tipo == TipoCobranca.CreditoAdicional || c.Tipo == TipoCobranca.AdicionalAnual))
                    .Select(c => new { c.Tipo, c.Adicionais }).ToListAsync(ct);
                var saidasNoMes = doCiclo.Where(c => c.Tipo == TipoCobranca.CreditoAdicional).Sum(c => -c.Adicionais)
                                  - doCiclo.Where(c => c.Tipo == TipoCobranca.AdicionalAnual).Sum(c => c.Adicionais);
                var novos = adicionais - linha.AdicionaisPagosNoCiclo;
                var voltando = Math.Clamp(saidasNoMes, 0, novos);
                foreach (var (qtd, desde) in new[] { (voltando, mes + 1), (novos - voltando, mes) })
                {
                    var restantes = 12 - desde + 1;
                    if (qtd == 0 || restantes <= 0) continue;
                    var c = await CobrarAvulsoComCreditoAsync(linha, plano, TipoCobranca.AdicionalAnual, qtd * plano.AdicionalAnualCentavos * restantes,
                        $"CareIn · {qtd} profissional(is) adicional(is), {restantes} mês(es) do anual", fuso, ct);
                    c.MesDoCiclo = desde; c.Meses = restantes; c.Adicionais = qtd; c.BaseMensalCentavos = 0;
                    ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaCriada,
                        $"adicional_anual:{c.Referencia};valor:{c.ValorCentavos};mes:{desde};meses:{restantes}", null);
                }
            }
            else if (12 - mes is var restantes and > 0)
            {
                var saem = linha.AdicionaisPagosNoCiclo - adicionais;
                var credito = saem * plano.AdicionalAnualCentavos * restantes;
                linha.CreditoCentavos += credito;
                db.Cobrancas.Add(new Cobranca
                {
                    ClinicaId = linha.ClinicaId, AssinaturaId = linha.Id, PlanoId = linha.PlanoId, ValorCentavos = credito,
                    Referencia = $"credito-{linha.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}",
                    Situacao = SituacaoCobranca.Paga, CriadaEm = agora, PagaEm = agora, Tipo = TipoCobranca.CreditoAdicional,
                    Ciclo = linha.Ciclo, MesDoCiclo = mes + 1, Meses = restantes, Adicionais = -saem,
                    AdicionalMensalCentavos = plano.AdicionalMensalCentavos
                });
                ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CreditoGerado,
                    $"credito:{credito};profissionais:{saem};meses:{restantes}", null);
            }
            linha.AdicionaisPagosNoCiclo = adicionais;
            await db.SaveChangesAsync(ct);
        }

        if (linha.ProximaAssinaturaNoGateway is not null)
        {
            await AjustarProximaAsync(linha, plano, ativos, ct);
            await db.SaveChangesAsync(ct);
        }

        var novo = ValorDaAssinatura(plano, linha.Periodicidade, ativos);
        if (novo == linha.ValorContratadoCentavos) return;
        await gateway.AlterarValorAsync(id, novo, ct);
        var antes = linha.ValorContratadoCentavos;
        linha.ValorContratadoCentavos = novo;
        linha.AdicionaisContratados = adicionais;
        linha.AtualizadoEm = agora;
        await AjustarPendentesAsync(linha, plano, TipoDaAssinatura(linha.Periodicidade), novo, adicionais, ct);
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaValorAlterado,
            $"assinatura:{id};antes:{antes};depois:{novo};profissionais:{ativos}", null);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A assinatura agendada para o próximo período passa a cobrar o valor de hoje, na forma DELA
    /// (mensal para quem sai do anual, anual para quem sai do mensal).</summary>
    private async Task AjustarProximaAsync(AssinaturaClinica linha, Plano plano, int ativos, CancellationToken ct)
    {
        if (linha.ProximaAssinaturaNoGateway is not { } proxima) return;
        var forma = linha.ProximaPeriodicidade ?? Periodicidade.Mensal;
        var valor = ValorDaAssinatura(plano, forma, ativos);
        if (valor == linha.ProximoValorCentavos) return;
        await gateway.AlterarValorAsync(proxima, valor, ct);
        linha.ProximoValorCentavos = valor;
        await AjustarPendentesAsync(linha, plano, TipoDaAssinatura(forma), valor, plano.Adicionais(ativos), ct);
    }

    /// <summary>As cobranças em aberto da assinatura acompanham o valor novo. O gateway já as mudou para o
    /// valor cheio; a que tinha desconto ou crédito abatido volta a ter (o crédito que não couber fica com a clínica).</summary>
    private async Task AjustarPendentesAsync(AssinaturaClinica linha, Plano plano, TipoCobranca tipo, int valor, int adicionais, CancellationToken ct)
    {
        foreach (var c in await db.Cobrancas.Where(c => c.Situacao == SituacaoCobranca.Pendente && c.Tipo == tipo).ToListAsync(ct))
        {
            c.ValorCentavos = valor;
            c.Adicionais = adicionais;
            c.PlanoId = plano.Id;
            c.BaseMensalCentavos = plano.PrecoMensalCentavos ?? 0;
            c.AdicionalMensalCentavos = plano.AdicionalMensalCentavos;
            Abater(linha, c, valor, await PercentualDaCobrancaAsync(c, ct));
            if (c.ValorCentavos != valor && c.IdNoGateway is { } idp) await gateway.AlterarValorPagamentoAsync(idp, c.ValorCentavos, ct);
        }
    }

    /// <summary>Uma cobrança avulsa do anual, abatendo o crédito da clínica. Coberta inteira pelo crédito =
    /// nada vai ao gateway (a linha nasce paga, valor zero). Grava na hora.</summary>
    private async Task<Cobranca> CobrarAvulsoComCreditoAsync(AssinaturaClinica linha, Plano plano, TipoCobranca tipo, int valor,
        string descricao, string fuso, CancellationToken ct)
    {
        var agora = Agora;
        var usado = Math.Min(linha.CreditoCentavos, valor);
        var liquido = valor - usado;
        Cobranca c;
        if (liquido > 0)
        {
            var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso));
            var m = await gateway.CobrarAvulsoAsync(linha.ClienteNoGateway!, $"{tipo.ToString().ToLowerInvariant()}-{linha.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}",
                liquido, descricao, hoje.AddDays(Math.Max(1, opcoesAsaas.DiasParaVencer)), ct);
            c = RegistrarMensalidade(linha, plano, m, tipo);
        }
        else
        {
            c = new Cobranca
            {
                ClinicaId = linha.ClinicaId, AssinaturaId = linha.Id, PlanoId = linha.PlanoId, ValorCentavos = 0,
                Referencia = $"credito-usado-{linha.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}",
                Situacao = SituacaoCobranca.Paga, CriadaEm = agora, PagaEm = agora, Tipo = tipo,
                BaseMensalCentavos = plano.PrecoMensalCentavos ?? 0, AdicionalMensalCentavos = plano.AdicionalMensalCentavos
            };
            db.Cobrancas.Add(c);
        }
        c.Ciclo = linha.Ciclo;
        c.CreditoAplicadoCentavos = usado;
        linha.CreditoCentavos -= usado;
        await db.SaveChangesAsync(ct);
        return c;
    }

    private static TipoCobranca TipoDaAssinatura(Periodicidade p) => p switch
    {
        Periodicidade.AnualParcelado => TipoCobranca.ParcelaAnual,
        Periodicidade.AnualAVista => TipoCobranca.Anuidade,
        _ => TipoCobranca.Mensalidade
    };

    // ==================================================================== renovação, troca e upgrade (dono)
    public const string SoNoAnual = "Isto vale só para o plano anual já pago.";

    /// <summary>NÃO renovar o anual: o ano em curso segue até o fim (12x: as parcelas que faltam continuam)
    /// e a assinatura acaba ali. Crédito que sobrou é devolvido agora.</summary>
    public async Task<PlanoDaClinicaDto> CancelarRenovacaoAsync(string? ip, CancellationToken ct)
    {
        if (!CobrancaLigada) throw new RegraDeNegocioException(CobrancaDesligada, conflito: true);
        var (assinatura, _, fuso) = await DoContextoAsync(ct);
        if (assinatura.Periodicidade == Periodicidade.Mensal || assinatura.CicloInicio is not { } inicio
            || assinatura.AssinaturaNoGateway is not { } sub)
            throw new RegraDeNegocioException(SoNoAnual, conflito: true);
        if (assinatura.RenovacaoCancelada) return await DaClinicaAsync(ct);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        await gateway.DefinirFimAsync(sub, UltimoDiaDoCiclo(inicio, fuso), ct);
        if (linha.ProximaAssinaturaNoGateway is { } proxima)
        {
            await gateway.CancelarAssinaturaAsync(proxima, ct);
            await CancelarPendentesDaProximaAsync(linha, ct);
            linha.ProximaAssinaturaNoGateway = null;
            linha.ProximoValorCentavos = null;
            linha.ProximaPeriodicidade = null;
        }
        await DevolverCreditoAsync(linha, ip, ct);
        linha.PlanoAgendadoId = null;     // não há próximo período para o plano agendado
        linha.PlanoAgendadoEm = null;
        linha.RenovacaoCancelada = true;
        linha.AtualizadoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.RenovacaoCancelada,
            $"assinatura:{sub};fim:{inicio.AddMonths(12):O}", ip);
        await db.SaveChangesAsync(ct);
        return await DaClinicaAsync(ct);
    }

    /// <summary>Troca da forma de pagamento, sempre no fim do que já foi pago e sem proporcional:
    /// do anual para o mensal no dia seguinte ao fim do ano; do mensal para o anual no próximo vencimento.
    /// A assinatura nova já nasce no gateway com esse primeiro vencimento e vira a principal no primeiro
    /// pagamento; a antiga para ali. O crédito que sobrou abate as cobranças da assinatura nova.</summary>
    public async Task<PlanoDaClinicaDto> TrocarPeriodicidadeAsync(string? periodicidade, string? ip, CancellationToken ct)
    {
        if (!CobrancaLigada) throw new RegraDeNegocioException(CobrancaDesligada, conflito: true);
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        var alvo = TextosPlanos.Periodicidade.DoTexto(periodicidade?.Trim()) ?? throw new RegraDeNegocioException("Periodicidade inválida.");
        if (assinatura.AssinaturaNoGateway is not { } sub || assinatura.ClienteNoGateway is not { } cliente)
            throw new RegraDeNegocioException("Assine o plano primeiro.", conflito: true);
        if (assinatura.ProximaAssinaturaNoGateway is not null)
        {
            if (assinatura.ProximaPeriodicidade == alvo) return await DaClinicaAsync(ct);
            throw new RegraDeNegocioException("Já há uma troca de forma de pagamento agendada.", conflito: true);
        }
        if (alvo == assinatura.Periodicidade) return await DaClinicaAsync(ct);

        DateOnly ultimoDia;
        if (assinatura.Periodicidade == Periodicidade.Mensal)
        {
            if (alvo == Periodicidade.Mensal) return await DaClinicaAsync(ct);
            if (plano.PrecoAnualParcelaCentavos is null) throw new RegraDeNegocioException("Este plano não tem anual.", conflito: true);
            if (assinatura.PagoAte is not { } pago || pago <= Agora)
                throw new RegraDeNegocioException("Pague a mensalidade em aberto antes de passar para o anual.", conflito: true);
            ultimoDia = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(pago, fuso)).AddDays(-1);
        }
        else
        {
            if (alvo != Periodicidade.Mensal)
                throw new RegraDeNegocioException("Entre 12x e à vista a troca é feita na renovação; fale com o CareIn.", conflito: true);
            if (assinatura.CicloInicio is not { } inicio) throw new RegraDeNegocioException(SoNoAnual, conflito: true);
            if (assinatura.RenovacaoCancelada)
                throw new RegraDeNegocioException("A renovação foi cancelada: o plano termina no fim do ano.", conflito: true);
            ultimoDia = UltimoDiaDoCiclo(inicio, fuso);
        }

        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        var valor = ValorDaAssinatura(plano, alvo, ativos);
        var clinica = await db.Clinicas.AsNoTracking().Select(c => new { c.Nome, c.EmailContato }).FirstAsync(ct);
        await gateway.DefinirFimAsync(sub, ultimoDia, ct);
        // Cobrança da assinatura antiga já gerada para depois do fim: sai (a nova cobre esse período).
        foreach (var p in await db.Cobrancas.Where(c => c.AssinaturaId == linha.Id && c.Situacao == SituacaoCobranca.Pendente
                                                        && c.Tipo == TipoDaAssinatura(linha.Periodicidade) && c.VenceEm > ultimoDia).ToListAsync(ct))
        {
            if (p.IdNoGateway is { } idp) await gateway.RemoverPagamentoAsync(idp, ct);
            await CancelarCobrancaAsync(linha, p, ct);
        }
        var nova = await gateway.AssinarAsync(
            new ClienteDeCobranca(linha.ClinicaId, clinica.Nome, linha.DocumentoCobranca!, clinica.EmailContato, cliente),
            $"clinica-{linha.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}", valor,
            $"CareIn · plano {plano.Nome} ({Descricao(alvo)})", ultimoDia.AddDays(1), ct, anual: alvo == Periodicidade.AnualAVista);
        linha.ProximaAssinaturaNoGateway = nova.IdAssinatura;
        linha.ProximoValorCentavos = valor;
        linha.ProximaPeriodicidade = alvo;
        linha.ContratarPrecos(plano);   // o anual do catálogo entra no contrato quando a clínica o escolhe
        if (nova.Primeira is { } m)
        {
            var primeira = RegistrarMensalidade(linha, plano, m, TipoDaAssinatura(alvo));
            await AplicarAbatimentosAsync(linha, primeira, ip, ct);
        }
        linha.AtualizadoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.PeriodicidadeAgendada,
            $"de:{TextosPlanos.Periodicidade.Texto(linha.Periodicidade)};para:{TextosPlanos.Periodicidade.Texto(alvo)};em:{ultimoDia.AddDays(1):yyyy-MM-dd};assinatura:{nova.IdAssinatura}", ip);
        await db.SaveChangesAsync(ct);
        return await DaClinicaAsync(ct);
    }

    /// <summary>Downgrade agendado: vale na primeira cobrança com vencimento no período novo (folga de
    /// 3 dias, o gateway gera antes). Assinatura e cobrança passam ao valor do plano menor.</summary>
    private async Task AplicarPlanoAgendadoAsync(AssinaturaClinica a, Cobranca c, AvisoDePagamento aviso, bool daProxima,
        string? ip, CancellationToken ct)
    {
        if (a.PlanoAgendadoId is not { } id || a.PlanoAgendadoEm is not { } em || aviso.IdAssinatura is not { } idSub) return;
        var vence = aviso.Vencimento ?? DateOnly.FromDateTime(Agora);
        if (vence < DateOnly.FromDateTime(em).AddDays(-3)) return;
        var novo = await db.Planos.AsNoTracking().FirstAsync(p => p.Id == id, ct);
        var forma = daProxima ? a.ProximaPeriodicidade ?? Periodicidade.Mensal : a.Periodicidade;
        var antes = a.PlanoId;
        a.PlanoAgendadoId = null;
        a.PlanoAgendadoEm = null;
        if (forma != Periodicidade.Mensal && novo.PrecoAnualParcelaCentavos is null || !novo.Cobravel)
        {
            log.LogWarning("Downgrade agendado descartado: o plano {PlanoId} não serve mais para a assinatura {AssinaturaId}.", id, a.Id);
            return;
        }
        var ativos = await db.Profissionais.IgnoreQueryFilters().AsNoTracking().CountAsync(x => x.ClinicaId == a.ClinicaId && x.Ativo, ct);
        var valor = ValorDaAssinatura(novo, forma, ativos);
        await gateway.AlterarValorAsync(idSub, valor, ct);
        await gateway.AlterarValorPagamentoAsync(aviso.IdPagamento, valor, ct);
        c.ValorCentavos = valor;
        c.PlanoId = novo.Id;
        c.Adicionais = novo.Adicionais(ativos);
        c.BaseMensalCentavos = novo.PrecoMensalCentavos ?? 0;
        c.AdicionalMensalCentavos = novo.AdicionalMensalCentavos;
        if (daProxima) a.ProximoValorCentavos = valor; else a.ValorContratadoCentavos = valor;
        a.PlanoId = novo.Id;
        a.ContratarPrecos(novo);
        a.AdicionaisContratados = novo.Adicionais(ativos);
        a.AtualizadoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, a.ClinicaId, null, AcoesTrilha.PlanoDaClinicaAlterado,
            $"plano:{antes}->{novo.Id};downgrade_agendado;valor:{valor};pagamento:{aviso.IdPagamento}", ip);
    }

    /// <summary>Menor cobrança que o gateway aceita (Asaas: R$ 5,00); o crédito nunca a deixa abaixo disso.</summary>
    public const int MinimoNoGateway = 500;

    /// <summary>Abate o crédito da clínica numa cobrança da assinatura ainda em aberto (renovação do anual
    /// ou mensalidade); o que não couber fica para a próxima.</summary>
    private async Task AplicarCreditoAsync(AssinaturaClinica a, Cobranca c, string? ip, CancellationToken ct)
    {
        if (a.CreditoCentavos <= 0 || c.Situacao != SituacaoCobranca.Pendente || c.IdNoGateway is not { } idp
            || c.Tipo is not (TipoCobranca.Anuidade or TipoCobranca.Mensalidade) || c.ValorCentavos <= MinimoNoGateway) return;
        var aplicado = Math.Min(a.CreditoCentavos, c.ValorCentavos - MinimoNoGateway);
        await gateway.AlterarValorPagamentoAsync(idp, c.ValorCentavos - aplicado, ct);
        c.ValorCentavos -= aplicado;
        c.CreditoAplicadoCentavos += aplicado;
        a.CreditoCentavos -= aplicado;
        ServicoTrilha.Registrar(db, relogio, a.ClinicaId, contexto.UsuarioId == 0 ? null : contexto.UsuarioId, AcoesTrilha.CreditoAplicado,
            $"pagamento:{idp};credito:{aplicado};resta:{a.CreditoCentavos}", ip);
    }

    /// <summary>Fim do período pago, quando um downgrade passa a valer: o fim do ano no anual (também se o
    /// mensal já está agendado para depois dele), ou o próximo vencimento no mensal.</summary>
    private static DateTime? FimDoPeriodo(AssinaturaClinica a) =>
        a.Periodicidade != Periodicidade.Mensal && a.CicloInicio is { } inicio ? inicio.AddMonths(12) : a.PagoAte;

    /// <summary>A forma de pagamento que vale depois do fim do período (a agendada, se houver).</summary>
    private static Periodicidade FormaDepois(AssinaturaClinica a) => a.ProximaPeriodicidade ?? a.Periodicidade;

    private string? MotivoNaoCabe(Plano novo, Periodicidade forma, int ativos) =>
        novo.LimiteProfissionais is { } teto && ativos > teto
            ? $"O plano {novo.Nome} vai até {teto} profissionais ativos; hoje são {ativos}. Desative profissionais antes de agendar."
            : forma != Periodicidade.Mensal && novo.PrecoAnualParcelaCentavos is null
                ? $"O plano {novo.Nome} não tem anual."
                : null;

    public async Task<IReadOnlyList<OpcaoDowngradeDto>> DowngradesAsync(CancellationToken ct)
    {
        var (assinatura, atual, fuso) = await DoContextoAsync(ct);
        if (!CobrancaLigada || assinatura.AssinaturaNoGateway is null || assinatura.RenovacaoCancelada
            || FimDoPeriodo(assinatura) is not { } fim) return [];
        var forma = FormaDepois(assinatura);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        int? PorMes(Plano p) => forma == Periodicidade.Mensal ? p.ValorMensalCentavos(ativos) : p.ValorParcelaAnualCentavos(ativos);
        if (PorMes(atual) is not { } hoje) return [];
        var valeEm = HorarioDaClinica.ParaLocal(fim, fuso).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var planos = await db.Planos.AsNoTracking().Where(p => p.Ativo && p.VisivelNaVenda && p.Id != atual.Id).OrderBy(p => p.Id).ToListAsync(ct);
        return planos
            .Where(p => p.Cobravel && (forma == Periodicidade.Mensal || p.PrecoAnualParcelaCentavos is not null))
            .Where(p => PorMes(p) is { } v && v <= hoje)
            .Select(p => new { p, motivo = MotivoNaoCabe(p, forma, ativos) })
            .Select(x => new OpcaoDowngradeDto(x.p.Id, x.p.Nome, x.p.Descricao, ValorDaAssinatura(x.p, forma, ativos),
                TextosPlanos.Periodicidade.Texto(forma), valeEm, x.motivo is null, x.motivo, x.p.WhatsappOficial, x.p.LimiteConexoes,
                x.p.LimiteProfissionais))
            .OrderByDescending(x => x.ValorCentavos)
            .ToList();
    }

    public async Task<PlanoDaClinicaDto> DesfazerTrocaAgendadaAsync(string? ip, CancellationToken ct)
    {
        var (assinatura, _, _) = await DoContextoAsync(ct);
        if (assinatura.PlanoAgendadoId is not { } agendado) return await DaClinicaAsync(ct);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        linha.PlanoAgendadoId = null;
        linha.PlanoAgendadoEm = null;
        linha.AtualizadoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.PlanoAgendadoDesfeito, $"plano:{agendado}", ip);
        await db.SaveChangesAsync(ct);
        return await DaClinicaAsync(ct);
    }

    /// <summary>Upgrade de plano pelo dono: vale NA HORA. Cobra a diferença por mês (no preço da forma de
    /// pagamento da clínica) pelos meses que faltam do período já pago, contando o mês em curso (sem
    /// proporcional por dia); as próximas cobranças já vêm no plano novo. Plano menor: só no fim do período.</summary>
    public async Task<PlanoDaClinicaDto> TrocarPlanoAsync(long planoId, string? ip, CancellationToken ct)
    {
        if (!CobrancaLigada) throw new RegraDeNegocioException(CobrancaDesligada, conflito: true);
        var (assinatura, antigo, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not { } sub)
            throw new RegraDeNegocioException("Assine o plano atual primeiro, ou peça outro em Quero contratar.", conflito: true);
        var novo = await db.Planos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planoId && p.Ativo && p.VisivelNaVenda, ct)
                   ?? throw new NaoEncontradoException("Plano não encontrado.");
        if (novo.Id == antigo.Id) return await DaClinicaAsync(ct);
        if (!novo.Cobravel) throw new RegraDeNegocioException(PlanoSemPreco, conflito: true);
        var tipo = assinatura.Periodicidade;
        if (tipo != Periodicidade.Mensal && novo.PrecoAnualParcelaCentavos is null)
            throw new RegraDeNegocioException("O plano escolhido não tem anual.", conflito: true);
        if (assinatura.ProximaPeriodicidade is { } depois && depois != Periodicidade.Mensal && novo.PrecoAnualParcelaCentavos is null)
            throw new RegraDeNegocioException($"A clínica já agendou o {Descricao(depois)}, e o plano {novo.Nome} não tem anual.", conflito: true);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        if (novo.LimiteProfissionais is { } teto && ativos > teto)
            throw new RegraDeNegocioException(MotivoNaoCabe(novo, Periodicidade.Mensal, ativos)!, conflito: true);

        int PorMes(Plano p) => tipo == Periodicidade.Mensal ? p.ValorMensalCentavos(ativos)!.Value : p.ValorParcelaAnualCentavos(ativos)!.Value;
        var diferencaMes = PorMes(novo) - PorMes(antigo);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        var agora = Agora;
        if (diferencaMes <= 0)
        {
            // Plano menor: só no fim do período pago, agendado (o dono pode desfazer até lá).
            if (linha.RenovacaoCancelada)
                throw new RegraDeNegocioException("A renovação foi cancelada: o plano termina no fim do ano.", conflito: true);
            var forma = FormaDepois(linha);
            if (MotivoNaoCabe(novo, forma, ativos) is { } motivo) throw new RegraDeNegocioException(motivo, conflito: true);
            if (FimDoPeriodo(linha) is not { } fim) throw new RegraDeNegocioException("Pague a cobrança em aberto primeiro.", conflito: true);
            linha.PlanoAgendadoId = novo.Id;
            linha.PlanoAgendadoEm = fim;
            linha.AtualizadoEm = agora;
            ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.PlanoAgendado,
                $"plano:{antigo.Id}->{novo.Id};em:{fim:O};valor:{ValorDaAssinatura(novo, forma, ativos)}", ip);
            await db.SaveChangesAsync(ct);
            return await DaClinicaAsync(ct);
        }
        linha.PlanoAgendadoId = null;   // upgrade desfaz um downgrade agendado
        linha.PlanoAgendadoEm = null;
        var meses = AcertoDoAnual.MesesRestantes(agora, linha.PagoAte);
        if (meses > 0)
        {
            var c = await CobrarAvulsoComCreditoAsync(linha, novo, TipoCobranca.DiferencaPlano, diferencaMes * meses,
                $"CareIn · diferença para o plano {novo.Nome}, {meses} mês(es)", fuso, ct);
            c.Meses = meses; c.Adicionais = 0; c.AdicionalMensalCentavos = 0;
            c.BaseMensalCentavos = novo.ValorMensalCentavos(ativos)!.Value - antigo.ValorMensalCentavos(ativos)!.Value;
            c.MesDoCiclo = linha.CicloInicio is { } ini && tipo != Periodicidade.Mensal ? AcertoDoAnual.MesDoCiclo(ini, agora) : null;
            c.PlanoId = novo.Id;
        }

        var valor = ValorDaAssinatura(novo, tipo, ativos);
        await gateway.AlterarValorAsync(sub, valor, ct);
        await AjustarProximaAsync(linha, novo, ativos, ct);
        await AjustarPendentesAsync(linha, novo, TipoDaAssinatura(tipo), valor, novo.Adicionais(ativos), ct);
        var antes = linha.PlanoId;
        linha.PlanoId = novo.Id;
        linha.ContratarPrecos(novo);
        linha.ValorContratadoCentavos = valor;
        linha.AdicionaisContratados = novo.Adicionais(ativos);
        if (tipo == Periodicidade.AnualAVista) linha.AdicionaisPagosNoCiclo = novo.Adicionais(ativos);
        linha.AtualizadoEm = agora;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.PlanoDaClinicaAlterado,
            $"plano:{antes}->{novo.Id};upgrade;diferenca_mes:{diferencaMes};meses:{meses}", ip);
        await db.SaveChangesAsync(ct);
        return await DaClinicaAsync(ct);
    }

    public async Task<IReadOnlyList<OpcaoUpgradeDto>> UpgradesAsync(CancellationToken ct)
    {
        var (assinatura, atual, _) = await DoContextoAsync(ct);
        if (!CobrancaLigada || assinatura.AssinaturaNoGateway is null) return [];
        var tipo = assinatura.Periodicidade;
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        int? PorMes(Plano p) => tipo == Periodicidade.Mensal ? p.ValorMensalCentavos(ativos) : p.ValorParcelaAnualCentavos(ativos);
        if (PorMes(atual) is not { } hoje) return [];
        var meses = AcertoDoAnual.MesesRestantes(Agora, assinatura.PagoAte);
        var planos = await db.Planos.AsNoTracking().Where(p => p.Ativo && p.VisivelNaVenda && p.Id != atual.Id).OrderBy(p => p.Id).ToListAsync(ct);
        return planos
            .Where(p => p.Cobravel && (p.LimiteProfissionais is not { } teto || ativos <= teto))
            .Select(p => (p, porMes: PorMes(p)))
            .Where(x => x.porMes is { } v && v > hoje)
            .Select(x => new OpcaoUpgradeDto(x.p.Id, x.p.Nome, x.p.Descricao, x.porMes!.Value, x.porMes!.Value - hoje, meses,
                (x.porMes!.Value - hoje) * meses, x.p.WhatsappOficial, x.p.LimiteConexoes, x.p.LimiteProfissionais))
            .OrderBy(x => x.PorMesCentavos)
            .ToList();
    }

    /// <summary>O último dia (local) do ano contratado: a assinatura do gateway não gera nada depois dele.</summary>
    private static DateOnly UltimoDiaDoCiclo(DateTime inicioUtc, string fuso) =>
        DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(inicioUtc.AddMonths(12), fuso)).AddDays(-1);

    private async Task CancelarPendentesDaProximaAsync(AssinaturaClinica linha, CancellationToken ct)
    {
        foreach (var c in await db.Cobrancas.Where(c => c.AssinaturaId == linha.Id && c.Situacao == SituacaoCobranca.Pendente
                                                        && c.Tipo == TipoDaAssinatura(linha.ProximaPeriodicidade ?? Periodicidade.Mensal)).ToListAsync(ct))
        {
            await CancelarCobrancaAsync(linha, c, ct);
        }
    }

    /// <summary>Devolve o crédito que sobrou (o ano não vai continuar): estorno na anuidade do ano.</summary>
    private async Task DevolverCreditoAsync(AssinaturaClinica linha, string? ip, CancellationToken ct)
    {
        if (linha.CreditoCentavos <= 0) return;
        var anuidade = await db.Cobrancas.Where(c => c.AssinaturaId == linha.Id && c.IdNoGateway != null
                                                     && c.Tipo == TipoCobranca.Anuidade && c.Situacao == SituacaoCobranca.Paga
                                                     && c.ValorCentavos > c.EstornadoCentavos)
            .OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);
        if (anuidade?.IdNoGateway is null) return;
        var parte = Math.Min(linha.CreditoCentavos, anuidade.ValorCentavos - anuidade.EstornadoCentavos);
        if (parte <= 0) return;
        await gateway.EstornarAsync(anuidade.IdNoGateway, parte, ct);
        anuidade.EstornadoCentavos += parte;
        linha.CreditoCentavos -= parte;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaEstornada,
            $"pagamento:{anuidade.IdNoGateway};valor:{parte};credito", ip);
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== cancelar (dono)
    public const string NadaACancelar = "A clínica não tem assinatura ativa para cancelar.";

    /// <summary>Simula o cancelamento: o que fica pago, até quando a clínica usa, e o acerto do anual.</summary>
    public async Task<CancelamentoDto> SimularCancelamentoAsync(CancellationToken ct)
    {
        var (assinatura, _, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is null) throw new RegraDeNegocioException(NadaACancelar, conflito: true);
        var (acerto, usaAte) = await CalcularAcertoAsync(assinatura, ct);
        return CancelamentoDto(assinatura, acerto, usaAte, fuso, false);
    }

    /// <summary>Cancela a assinatura. Sem multa; a clínica usa até o fim do que já pagou e nada se apaga.
    /// Anual em 12x: as parcelas seguintes saem e o desconto dos meses usados vira UMA cobrança. Anual à
    /// vista: devolve o que foi pago além dos meses usados no preço mensal (o crédito de quem saiu já está
    /// na conta). Cada passo no gateway é gravado na hora, então repetir o pedido depois de uma falha não
    /// cobra nem devolve duas vezes.</summary>
    public async Task<CancelamentoDto> CancelarAsync(string? ip, CancellationToken ct)
    {
        if (!CobrancaLigada) throw new RegraDeNegocioException(CobrancaDesligada, conflito: true);
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not { } idAssinatura) throw new RegraDeNegocioException(NadaACancelar, conflito: true);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        var (acerto, usaAte) = await CalcularAcertoAsync(linha, ct);
        var agora = Agora;

        if (acerto.DevolverCentavos > 0)
        {
            var falta = acerto.DevolverCentavos;
            var pagas = await db.Cobrancas.Where(c => c.Situacao == SituacaoCobranca.Paga && c.IdNoGateway != null && c.Ciclo == linha.Ciclo
                    && (c.Tipo == TipoCobranca.Anuidade || c.Tipo == TipoCobranca.AdicionalAnual || c.Tipo == TipoCobranca.DiferencaPlano))
                .OrderBy(c => c.Tipo == TipoCobranca.Anuidade ? 0 : 1).ThenByDescending(c => c.Id).ToListAsync(ct);
            foreach (var c in pagas)
            {
                var parte = Math.Min(falta, c.ValorCentavos - c.EstornadoCentavos);
                if (parte <= 0) continue;
                await gateway.EstornarAsync(c.IdNoGateway!, parte, ct);
                c.EstornadoCentavos += parte;
                ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaEstornada,
                    $"pagamento:{c.IdNoGateway};valor:{parte}", ip);
                await db.SaveChangesAsync(ct);
                falta -= parte;
                if (falta == 0) break;
            }
        }

        if (acerto.CobrarCentavos > 0 && linha.ClienteNoGateway is { } cliente
            && !await db.Cobrancas.AnyAsync(c => c.Tipo == TipoCobranca.AcertoDesconto && c.AssinaturaId == linha.Id
                                                 && c.Ciclo == linha.Ciclo && c.Situacao != SituacaoCobranca.Cancelada, ct))
        {
            var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso));
            var m = await gateway.CobrarAvulsoAsync(cliente, $"acerto-{linha.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}",
                acerto.CobrarCentavos, $"CareIn · desconto do anual ({acerto.MesesUsados} mês(es) usados no preço mensal)",
                hoje.AddDays(Math.Max(1, opcoesAsaas.DiasParaVencer)), ct);
            var c = RegistrarMensalidade(linha, plano, m, TipoCobranca.AcertoDesconto);
            c.Meses = acerto.MesesUsados; c.Ciclo = linha.Ciclo;
            await db.SaveChangesAsync(ct);
        }

        await gateway.CancelarAssinaturaAsync(idAssinatura, ct);
        if (linha.ProximaAssinaturaNoGateway is { } proxima) await gateway.CancelarAssinaturaAsync(proxima, ct);
        foreach (var c in await db.Cobrancas.Where(c => c.Situacao == SituacaoCobranca.Pendente
                     && c.Tipo != TipoCobranca.AcertoDesconto && c.Tipo != TipoCobranca.AdicionalAnual && c.Tipo != TipoCobranca.DiferencaPlano).ToListAsync(ct))
        {
            await CancelarCobrancaAsync(linha, c, ct);
        }
        // No mensal não há acerto: o crédito que sobrou (de um anual à vista anterior) é devolvido.
        if (linha.Periodicidade == Periodicidade.Mensal) await DevolverCreditoAsync(linha, ip, ct);
        linha.Situacao = SituacaoAssinatura.Cancelada;
        linha.PagoAte = usaAte;
        linha.AssinaturaNoGateway = null;
        linha.ProximaAssinaturaNoGateway = null;
        linha.ProximoValorCentavos = null;
        linha.ValorContratadoCentavos = null;
        linha.ContratarPrecos(null);
        linha.ProximaPeriodicidade = null;
        linha.PlanoAgendadoId = null;
        linha.PlanoAgendadoEm = null;
        linha.CreditoCentavos = 0;            // anual: já entrou no acerto; mensal: devolvido acima
        linha.AtualizadoEm = agora;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.PlanoCancelado,
            $"assinatura:{idAssinatura};periodicidade:{TextosPlanos.Periodicidade.Texto(linha.Periodicidade)};meses_usados:{acerto.MesesUsados};"
            + $"cobrar:{acerto.CobrarCentavos};devolver:{acerto.DevolverCentavos}", ip);
        await db.SaveChangesAsync(ct);
        return CancelamentoDto(linha, acerto, usaAte, fuso, true);
    }

    private async Task<(Acerto, DateTime?)> CalcularAcertoAsync(AssinaturaClinica a, CancellationToken ct)
    {
        if (a.Periodicidade == Periodicidade.Mensal || a.CicloInicio is not { } inicio)
            return (new Acerto(0, 0, 0, 0, 0), a.PagoAte);
        var pagos = (await db.Cobrancas.AsNoTracking()
                .Where(c => c.Situacao == SituacaoCobranca.Paga && c.AssinaturaId == a.Id && c.Ciclo == a.Ciclo && c.MesDoCiclo != null)
                .ToListAsync(ct))
            .Select(c => new PagoNoCiclo(c.Tipo, c.MesDoCiclo!.Value, c.Meses, c.Adicionais,
                // Crédito do mesmo ciclo já está no pago (saiu do que foi pago); só a anuidade de renovação traz
                // crédito do ciclo anterior, e esse conta como pago neste ciclo.
                c.Tipo == TipoCobranca.CreditoAdicional ? 0
                    : c.ValorCentavos - c.EstornadoCentavos + (c.Tipo == TipoCobranca.Anuidade ? c.CreditoAplicadoCentavos : 0),
                c.BaseMensalCentavos, c.AdicionalMensalCentavos, c.DescontoCentavos, c.DescontoMeses))
            .ToList();
        var acerto = AcertoDoAnual.Calcular(a.Periodicidade, pagos, AcertoDoAnual.MesDoCiclo(inicio, Agora));
        // À vista: usa até o fim do mês do ano em curso (os meses seguintes são devolvidos). Em 12x: até o pago.
        var usaAte = a.Periodicidade == Periodicidade.AnualAVista ? inicio.AddMonths(acerto.MesesUsados) : a.PagoAte;
        return (acerto, usaAte);
    }

    private static CancelamentoDto CancelamentoDto(AssinaturaClinica a, Acerto x, DateTime? usaAte, string fuso, bool feito) =>
        new(TextosPlanos.Periodicidade.Texto(a.Periodicidade), x.MesesUsados, x.ValorCheioCentavos, x.ValorPagoCentavos,
            x.CobrarCentavos, x.DevolverCentavos,
            usaAte is { } u ? HorarioDaClinica.ParaLocal(u, fuso).AddTicks(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
            feito);

    private async Task<CobrancaDto?> PendenteAsync(string fuso, CancellationToken ct) =>
        await db.Cobrancas.AsNoTracking().Where(c => c.Situacao == SituacaoCobranca.Pendente)
            .OrderBy(c => c.VenceEm).FirstOrDefaultAsync(ct) is { } c ? Dto(c, fuso) : null;

    /// <summary>Uma mensalidade gerada pelo gateway entra como pendente (uma vez só, pelo id dela).</summary>
    private Cobranca RegistrarMensalidade(AssinaturaClinica a, Plano plano, MensalidadeNoGateway m, TipoCobranca? tipo = null)
    {
        var t = tipo ?? TipoDaAssinatura(a.Periodicidade);
        var c = new Cobranca
        {
            ClinicaId = a.ClinicaId, AssinaturaId = a.Id, PlanoId = a.PlanoId, ValorCentavos = m.ValorCentavos,
            Referencia = m.IdNoGateway, IdNoGateway = m.IdNoGateway, UrlPagamento = m.UrlPagamento,
            VenceEm = m.Vencimento == default ? null : m.Vencimento, CriadaEm = Agora,
            Tipo = t, Meses = t == TipoCobranca.Anuidade ? 12 : 1, Adicionais = a.AdicionaisContratados,
            BaseMensalCentavos = plano.PrecoMensalCentavos ?? 0, AdicionalMensalCentavos = plano.AdicionalMensalCentavos
        };
        db.Cobrancas.Add(c);
        return c;
    }

    private async Task<(AssinaturaClinica, Plano, string)> DoContextoAsync(CancellationToken ct)
    {
        var x = await (
                from a in db.AssinaturasClinica.AsNoTracking()
                join p in db.Planos.AsNoTracking() on a.PlanoId equals p.Id
                join c in db.Clinicas.AsNoTracking() on a.ClinicaId equals c.Id
                select new { a, p, c.FusoHorario })
            .FirstOrDefaultAsync(ct)
            ?? throw new NaoEncontradoException("A clínica ainda não tem plano. Fale com o CareIn.");
        // Daqui para baixo, `plano` traz o preço CONTRATADO: o do catálogo só vale para quem assina depois.
        return (x.a, x.p.ComPrecosDe(x.a), x.FusoHorario);
    }

    private static CobrancaDto Dto(Cobranca c, string fuso) =>
        new(c.Id, c.ValorCentavos, TextosPlanos.SituacaoCobranca.Texto(c.Situacao), Hora(c.CriadaEm, fuso)!, Hora(c.PagaEm, fuso),
            c.Situacao == SituacaoCobranca.Pendente ? c.UrlPagamento : null,
            c.VenceEm?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), c.DescontoCentavos);

    private static string? Hora(DateTime? utc, string fuso) =>
        utc is { } u ? HorarioDaClinica.ParaLocal(u, fuso).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;

    // ==================================================================== webhook do gateway
    /// <summary>O token do webhook JÁ FOI conferido pela rota. Aqui: o pagamento é de uma assinatura
    /// NOSSA (pelo id dela no gateway) ou de uma cobrança avulsa que NÓS criamos (pelo id do pagamento),
    /// e o valor é EXATAMENTE o contratado (ou o da avulsa) — senão nada se libera. Entrega repetida não
    /// paga duas vezes. Mensalidade e parcela do anual: +1 mês; anuidade: +12 meses e ano novo;
    /// adicional proporcional e acerto do desconto: só ficam pagos.</summary>
    public async Task<ResultadoPagamento> ProcessarPagamentoAsync(AvisoDePagamento aviso, string? ip, CancellationToken ct)
    {
        if (aviso.Evento == EventoDePagamento.Outro || string.IsNullOrEmpty(aviso.IdPagamento)) return ResultadoPagamento.Ignorado;

        await using var transacao = await db.Database.BeginTransactionAsync(ct);
        AssinaturaClinica? assinatura;
        Cobranca? cobranca;
        if (!string.IsNullOrEmpty(aviso.IdAssinatura))
        {
            assinatura = await db.AssinaturasClinica
                .FromSqlInterpolated($"select * from assinaturas_clinica where assinatura_no_gateway = {aviso.IdAssinatura} or proxima_assinatura_no_gateway = {aviso.IdAssinatura} for update")
                .IgnoreQueryFilters().AsAsyncEnumerable().FirstOrDefaultAsync(ct);
            cobranca = assinatura is null ? null : await db.Cobrancas.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.ClinicaId == assinatura.ClinicaId && c.IdNoGateway == aviso.IdPagamento, ct);
        }
        else
        {
            // Avulsa: só vale se fomos nós que a criamos (ela já existe aqui, com o valor certo).
            var avulsa = await db.Cobrancas.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.IdNoGateway == aviso.IdPagamento && (c.Tipo == TipoCobranca.AdicionalAnual || c.Tipo == TipoCobranca.AcertoDesconto
                                                                     || c.Tipo == TipoCobranca.DiferencaPlano))
                .Select(c => new { c.AssinaturaId, c.ClinicaId }).FirstOrDefaultAsync(ct);
            assinatura = avulsa is null ? null : await db.AssinaturasClinica
                .FromSqlInterpolated($"select * from assinaturas_clinica where id = {avulsa.AssinaturaId} for update")
                .IgnoreQueryFilters().AsAsyncEnumerable().FirstOrDefaultAsync(ct);
            cobranca = assinatura is null ? null : await db.Cobrancas.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.ClinicaId == assinatura.ClinicaId && c.IdNoGateway == aviso.IdPagamento, ct);
            if (cobranca is null) assinatura = null;
        }
        if (assinatura is null)
        {
            log.LogWarning("Pagamento de assinatura ou cobrança desconhecida ignorado.");
            return ResultadoPagamento.ReferenciaDesconhecida;
        }

        if (cobranca?.Situacao == SituacaoCobranca.Paga) return ResultadoPagamento.JaProcessado;
        var daProxima = aviso.IdAssinatura is not null && aviso.IdAssinatura == assinatura.ProximaAssinaturaNoGateway;
        var plano = (await db.Planos.AsNoTracking().FirstAsync(p => p.Id == assinatura.PlanoId, ct)).ComPrecosDe(assinatura);
        if (cobranca is null)
        {
            cobranca = RegistrarMensalidade(assinatura, plano,
                new MensalidadeNoGateway(aviso.IdPagamento, aviso.ValorCentavos, aviso.Vencimento ?? default, aviso.UrlPagamento),
                daProxima ? TipoDaAssinatura(assinatura.ProximaPeriodicidade ?? Periodicidade.Mensal) : null);
            if (aviso.Evento == EventoDePagamento.Criado)
            {
                // Primeira cobrança do período novo: o downgrade agendado passa a valer; depois entram o
                // desconto da clínica e o crédito que sobrou.
                await AplicarPlanoAgendadoAsync(assinatura, cobranca, aviso, daProxima, ip, ct);
                await AplicarAbatimentosAsync(assinatura, cobranca, ip, ct);
                await db.SaveChangesAsync(ct);
                await transacao.CommitAsync(ct);
                return ResultadoPagamento.Ignorado;
            }
        }
        cobranca.UrlPagamento ??= aviso.UrlPagamento;

        if (aviso.Evento == EventoDePagamento.Criado)
        {
            await db.SaveChangesAsync(ct);
            await transacao.CommitAsync(ct);
            return ResultadoPagamento.Ignorado;
        }

        var avulsaDoAnual = cobranca.Tipo is TipoCobranca.AdicionalAnual or TipoCobranca.AcertoDesconto or TipoCobranca.DiferencaPlano;
        var esperado = avulsaDoAnual || cobranca.CreditoAplicadoCentavos > 0 || cobranca.DescontoCentavos > 0 ? cobranca.ValorCentavos
            : daProxima ? assinatura.ProximoValorCentavos : assinatura.ValorContratadoCentavos;
        if (aviso.ValorCentavos != esperado || cobranca.ValorCentavos != aviso.ValorCentavos)
        {
            log.LogWarning("Pagamento recusado: valor não confere com o contratado da assinatura {AssinaturaId}.", assinatura.Id);
            ServicoTrilha.Registrar(db, relogio, assinatura.ClinicaId, null, AcoesTrilha.CobrancaRecusada,
                $"pagamento:{aviso.IdPagamento};esperado:{esperado};veio:{aviso.ValorCentavos}", ip);
            await db.SaveChangesAsync(ct);
            await transacao.CommitAsync(ct);
            return ResultadoPagamento.ValorDivergente;
        }

        var agora = Agora;
        cobranca.Situacao = SituacaoCobranca.Paga;
        cobranca.PagaEm = agora;

        if (daProxima)
        {
            // Primeiro pagamento do mensal agendado: o mensal vira a assinatura da clínica.
            assinatura.AssinaturaNoGateway = assinatura.ProximaAssinaturaNoGateway;
            assinatura.ValorContratadoCentavos = assinatura.ProximoValorCentavos;
            assinatura.ProximaAssinaturaNoGateway = null;
            assinatura.ProximoValorCentavos = null;
            assinatura.Periodicidade = assinatura.ProximaPeriodicidade ?? Periodicidade.Mensal;
            assinatura.ProximaPeriodicidade = null;
            assinatura.CicloInicio = null;
            assinatura.RenovacaoCancelada = false;
            assinatura.AdicionaisPagosNoCiclo = 0;
        }

        if (!avulsaDoAnual)
        {
            // A partir do que já estava pago (pagar adiantado não perde dias), ou de agora.
            var base_ = assinatura.PagoAte is { } pago && pago > agora ? pago : agora;
            switch (cobranca.Tipo)
            {
                case TipoCobranca.Anuidade:
                    assinatura.Ciclo += 1;
                    assinatura.CicloInicio = base_;
                    assinatura.AdicionaisPagosNoCiclo = cobranca.Adicionais;
                    cobranca.Ciclo = assinatura.Ciclo; cobranca.MesDoCiclo = 1; cobranca.Meses = 12;
                    assinatura.PagoAte = base_.AddMonths(12);
                    break;
                case TipoCobranca.ParcelaAnual:
                    var pagasNoAno = assinatura.CicloInicio is null ? 12 : await db.Cobrancas.IgnoreQueryFilters()
                        .CountAsync(c => c.AssinaturaId == assinatura.Id && c.Ciclo == assinatura.Ciclo
                                         && c.Tipo == TipoCobranca.ParcelaAnual && c.Situacao == SituacaoCobranca.Paga && c.Id != cobranca.Id, ct);
                    if (pagasNoAno >= 12)
                    {
                        assinatura.Ciclo += 1;
                        assinatura.CicloInicio = base_;
                        pagasNoAno = 0;
                    }
                    cobranca.Ciclo = assinatura.Ciclo; cobranca.MesDoCiclo = pagasNoAno + 1; cobranca.Meses = 1;
                    assinatura.PagoAte = base_.AddMonths(1);
                    break;
                default:
                    assinatura.PagoAte = base_.AddMonths(1);
                    break;
            }
            assinatura.Situacao = SituacaoAssinatura.Ativa;
            assinatura.PilotoAte = null;
        }
        assinatura.AtualizadoEm = agora;

        ServicoTrilha.Registrar(db, relogio, assinatura.ClinicaId, null, AcoesTrilha.CobrancaPaga,
            $"pagamento:{aviso.IdPagamento};valor:{aviso.ValorCentavos};tipo:{TextosPlanos.TipoCobranca.Texto(cobranca.Tipo)}", ip);
        await db.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);
        return ResultadoPagamento.Liberado;
    }
}

/// <summary>Cobrança desligada: assinar é recusa, nunca um link inventado.</summary>
public sealed class GatewayNaoConfigurado : IGatewayCobranca
{
    public Task<AssinaturaNoGateway> AssinarAsync(ClienteDeCobranca cliente, string referencia, int valorCentavos,
        string descricao, DateOnly primeiroVencimento, CancellationToken ct, bool anual = false) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task CancelarAssinaturaAsync(string idAssinatura, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task AlterarValorAsync(string idAssinatura, int valorCentavos, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task<MensalidadeNoGateway> CobrarAvulsoAsync(string idCliente, string referencia, int valorCentavos, string descricao,
        DateOnly vencimento, CancellationToken ct) => throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task EstornarAsync(string idPagamento, int valorCentavos, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task RemoverPagamentoAsync(string idPagamento, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task DefinirFimAsync(string idAssinatura, DateOnly ultimoDia, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task AlterarValorPagamentoAsync(string idPagamento, int valorCentavos, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);
}

/// <summary>A assinatura (plano) da clínica, lida SEM tenant para os motores e o envio.</summary>
public static class LeituraDoPlano
{
    /// <summary>O teto de números: o ajuste do operador, senão o do plano, senão o padrão (5).</summary>
    public static async Task<int> LimiteConexoesAsync(CareInDbContext db, long clinicaId, CancellationToken ct)
    {
        var ajuste = await db.Clinicas.IgnoreQueryFilters().AsNoTracking().Where(c => c.Id == clinicaId)
            .Select(c => c.LimiteConexoes).FirstOrDefaultAsync(ct);
        return ajuste ?? await LimiteDoPlanoAsync(db, clinicaId, ct);
    }

    /// <summary>O teto do plano, sem olhar o ajuste próprio da clínica.</summary>
    public static async Task<int> LimiteDoPlanoAsync(CareInDbContext db, long clinicaId, CancellationToken ct)
    {
        var (_, plano) = await DaClinicaAsync(db, clinicaId, ct);
        return plano?.LimiteConexoes ?? Clinica.LimiteConexoesPadrao;
    }

    /// <summary>Quantos profissionais ativos o plano da clínica permite (nulo = sem limite).</summary>
    /// <summary>Teto de profissionais ativos: o do plano, e o do plano menor já agendado (para o downgrade
    /// não chegar com profissionais a mais).</summary>
    public static async Task<int?> LimiteProfissionaisAsync(CareInDbContext db, long clinicaId, CancellationToken ct)
    {
        var (a, p) = await DaClinicaAsync(db, clinicaId, ct);
        var agendado = a?.PlanoAgendadoId is { } id
            ? await db.Planos.AsNoTracking().Where(x => x.Id == id).Select(x => x.LimiteProfissionais).FirstOrDefaultAsync(ct)
            : null;
        return (p?.LimiteProfissionais, agendado) switch
        {
            ({ } x, { } y) => Math.Min(x, y),
            (var x, var y) => x ?? y
        };
    }

    public static async Task<(AssinaturaClinica? Assinatura, Plano? Plano)> DaClinicaAsync(
        CareInDbContext db, long clinicaId, CancellationToken ct)
    {
        var x = await (
                from a in db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking()
                join p in db.Planos.AsNoTracking() on a.PlanoId equals p.Id
                where a.ClinicaId == clinicaId
                select new { a, p })
            .FirstOrDefaultAsync(ct);
        return (x?.a, x?.p);
    }
}
