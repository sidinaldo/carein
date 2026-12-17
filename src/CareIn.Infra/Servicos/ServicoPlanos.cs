using System.Globalization;
using System.Security.Cryptography;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Planos;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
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
public sealed class ServicoPlanos(
    CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, OpcoesCobranca opcoes, OpcoesAsaas opcoesAsaas,
    IGatewayCobranca gateway, ILogger<ServicoPlanos> log) : IServicoPlanos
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

    /// <summary>O plano é AO VIVO: mudar recurso ou limite muda todas as clínicas nele. Mudar o PREÇO
    /// vale para as próximas cobranças; a pendente guarda o valor de quando nasceu.</summary>
    public async Task<PlanoDto> AlterarPlanoAsync(long planoId, DadosPlano dados, CancellationToken ct)
    {
        var plano = await db.Planos.FirstOrDefaultAsync(p => p.Id == planoId, ct)
                    ?? throw new NaoEncontradoException("Plano não encontrado.");
        if (plano.Codigo == Plano.CodigoPiloto && (!dados.Gratuito || !dados.Ativo))
            throw new RegraDeNegocioException("O plano piloto continua gratuito e ativo.");
        Preencher(plano, dados);
        await db.SaveChangesAsync(ct);
        var uso = await db.AssinaturasClinica.IgnoreQueryFilters().CountAsync(a => a.PlanoId == planoId, ct);
        return Dto(plano, uso);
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
        plano.Ativo = d.Ativo;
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
            p.ProfissionaisIncluidos, p.PrecoProfissionalAdicionalCentavos, p.PrecoAnualParcelaCentavos);

    // ==================================================================== plano da clínica (operador)
    public async Task<PlanoDaClinicaResumo> DefinirPlanoDaClinicaAsync(
        long clinicaId, DefinicaoPlanoDaClinica definicao, string? ip, CancellationToken ct)
    {
        var clinica = await db.Clinicas.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(c => c.Id == clinicaId, ct)
                      ?? throw new NaoEncontradoException("Clínica não encontrada.");
        var plano = await db.Planos.FirstOrDefaultAsync(p => p.Id == definicao.PlanoId, ct)
                    ?? throw new NaoEncontradoException("Plano não encontrado.");
        var assinatura = await db.AssinaturasClinica.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.ClinicaId == clinicaId, ct);
        if (!plano.Ativo && assinatura?.PlanoId != plano.Id)
            throw new RegraDeNegocioException("Este plano está arquivado: não recebe clínica nova.");

        DateTime? pilotoAte = null;
        if (plano.Gratuito && !string.IsNullOrWhiteSpace(definicao.PilotoAte))
        {
            if (!DateOnly.TryParseExact(definicao.PilotoAte.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia))
                throw new RegraDeNegocioException("Data do fim do piloto inválida.");
            // Vale até o FIM do dia local da clínica.
            pilotoAte = HorarioDaClinica.ParaUtc(dia.AddDays(1).ToDateTime(TimeOnly.MinValue), clinica.FusoHorario);
        }
        else if (!plano.Gratuito && !string.IsNullOrWhiteSpace(definicao.PilotoAte))
            throw new RegraDeNegocioException("Prazo de piloto só vale no plano gratuito.");

        var agora = Agora;
        if (assinatura is null)
        {
            assinatura = new AssinaturaClinica { ClinicaId = clinicaId, CriadoEm = agora };
            db.AssinaturasClinica.Add(assinatura);
        }
        var antes = assinatura.PlanoId;
        // Trocar de plano encerra a assinatura do gateway do plano anterior (a clínica assina de novo
        // no plano novo, no preço novo). O que já foi pago continua valendo até `pago_ate`.
        if (antes != plano.Id && assinatura.AssinaturaNoGateway is { } antiga)
        {
            await gateway.CancelarAssinaturaAsync(antiga, ct);
            assinatura.AssinaturaNoGateway = null;
            assinatura.ValorContratadoCentavos = null;
            // As mensalidades em aberto da assinatura encerrada saem junto (o gateway também as remove).
            var abertas = await db.Cobrancas.IgnoreQueryFilters()
                .Where(c => c.ClinicaId == clinicaId && c.Situacao == SituacaoCobranca.Pendente).ToListAsync(ct);
            foreach (var c in abertas) c.Situacao = SituacaoCobranca.Cancelada;
        }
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
        await db.SaveChangesAsync(ct);
        return Resumo(assinatura, plano, clinica.FusoHorario);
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
        var cobrancas = await db.Cobrancas.AsNoTracking().OrderByDescending(c => c.CriadaEm).Take(12).ToListAsync(ct);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        return new PlanoDaClinicaDto(resumo, plano.Descricao, plano.PrecoMensalCentavos, plano.WhatsappOficial,
            plano.LimiteConexoes, CobrancaLigada && plano.Cobravel && assinatura.AssinaturaNoGateway is null, Aviso(resumo),
            cobrancas.Select(c => Dto(c, fuso)).ToList(),
            assinatura.DocumentoCobranca is { } doc ? DocumentoFiscal.Formatar(doc) : null,
            assinatura.AssinaturaNoGateway is not null, plano.LimiteProfissionais, ativos, plano.ProfissionaisIncluidos,
            plano.PrecoProfissionalAdicionalCentavos, plano.PrecoAnualParcelaCentavos, plano.ValorMensalCentavos(ativos),
            assinatura.ValorContratadoCentavos);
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
        "piloto_vencido" => "O piloto terminou. Lembretes, ofertas da lista de espera e respostas automáticas pararam; a agenda, as conversas e o prontuário continuam. Fale com o CareIn para seguir.",
        "em_dia" when r.Avisar => $"O plano vale até {DataBr(r.VenceEm)}.",
        "em_atraso" => "O pagamento do plano está atrasado. Em poucos dias as mensagens automáticas param.",
        "vencido" => "O plano está vencido: lembretes e mensagens automáticas pararam. A agenda, as conversas e o prontuário continuam.",
        "cancelado" => "O plano da clínica está cancelado: mensagens automáticas não saem.",
        _ => null
    };

    private static string? DataBr(string? iso) =>
        iso is { Length: 10 } ? $"{iso[8..10]}/{iso[5..7]}/{iso[..4]}" : iso;

    /// <summary>O dono assina o plano pago: UMA assinatura mensal no gateway, no valor do catálogo
    /// (cópia guardada em `valor_contratado_centavos`). Repetir o pedido devolve o que já existe.</summary>
    public async Task<CobrancaDto?> AssinarAsync(string? ip, CancellationToken ct)
    {
        if (!CobrancaLigada) throw new RegraDeNegocioException(CobrancaDesligada, conflito: true);
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        if (!plano.Cobravel) throw new RegraDeNegocioException(PlanoSemPreco, conflito: true);
        if (assinatura.DocumentoCobranca is null) throw new RegraDeNegocioException(SemDocumento, conflito: true);

        if (assinatura.AssinaturaNoGateway is not null) return await PendenteAsync(fuso, ct);

        var clinica = await db.Clinicas.AsNoTracking().Select(c => new { c.Nome, c.EmailContato, c.FusoHorario }).FirstAsync(ct);
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(Agora, clinica.FusoHorario));
        var referencia = $"clinica-{assinatura.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}";
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        var valor = plano.ValorMensalCentavos(ativos)!.Value;
        var noGateway = await gateway.AssinarAsync(
            new ClienteDeCobranca(assinatura.ClinicaId, clinica.Nome, assinatura.DocumentoCobranca, clinica.EmailContato, assinatura.ClienteNoGateway),
            referencia, valor, $"CareIn · plano {plano.Nome}", hoje.AddDays(Math.Max(1, opcoesAsaas.DiasParaVencer)), ct);

        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        linha.ClienteNoGateway = noGateway.IdCliente;
        linha.AssinaturaNoGateway = noGateway.IdAssinatura;
        linha.ValorContratadoCentavos = valor;
        linha.AtualizadoEm = Agora;
        if (noGateway.Primeira is { } m) RegistrarMensalidade(linha, m);
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaCriada,
            $"assinatura:{noGateway.IdAssinatura};valor:{valor}", ip);
        await db.SaveChangesAsync(ct);
        return await PendenteAsync(fuso, ct);
    }

    public async Task AjustarValorAsync(CancellationToken ct)
    {
        if (!CobrancaLigada) return;
        var (assinatura, plano, _) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not { } id) return;
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        if (plano.ValorMensalCentavos(ativos) is not { } novo || novo == assinatura.ValorContratadoCentavos) return;

        await gateway.AlterarValorAsync(id, novo, ct);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        var antes = linha.ValorContratadoCentavos;
        linha.ValorContratadoCentavos = novo;
        linha.AtualizadoEm = Agora;
        foreach (var c in await db.Cobrancas.Where(c => c.Situacao == SituacaoCobranca.Pendente).ToListAsync(ct))
            c.ValorCentavos = novo;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaValorAlterado,
            $"assinatura:{id};antes:{antes};depois:{novo};profissionais:{ativos}", null);
        await db.SaveChangesAsync(ct);
    }

    private async Task<CobrancaDto?> PendenteAsync(string fuso, CancellationToken ct) =>
        await db.Cobrancas.AsNoTracking().Where(c => c.Situacao == SituacaoCobranca.Pendente)
            .OrderBy(c => c.VenceEm).FirstOrDefaultAsync(ct) is { } c ? Dto(c, fuso) : null;

    /// <summary>Uma mensalidade gerada pelo gateway entra como pendente (uma vez só, pelo id dela).</summary>
    private Cobranca RegistrarMensalidade(AssinaturaClinica a, MensalidadeNoGateway m)
    {
        var c = new Cobranca
        {
            ClinicaId = a.ClinicaId, AssinaturaId = a.Id, PlanoId = a.PlanoId, ValorCentavos = m.ValorCentavos,
            Referencia = m.IdNoGateway, IdNoGateway = m.IdNoGateway, UrlPagamento = m.UrlPagamento,
            VenceEm = m.Vencimento == default ? null : m.Vencimento, CriadaEm = Agora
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
        return (x.a, x.p, x.FusoHorario);
    }

    private static CobrancaDto Dto(Cobranca c, string fuso) =>
        new(c.Id, c.ValorCentavos, TextosPlanos.SituacaoCobranca.Texto(c.Situacao), Hora(c.CriadaEm, fuso)!, Hora(c.PagaEm, fuso),
            c.Situacao == SituacaoCobranca.Pendente ? c.UrlPagamento : null,
            c.VenceEm?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static string? Hora(DateTime? utc, string fuso) =>
        utc is { } u ? HorarioDaClinica.ParaLocal(u, fuso).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;

    // ==================================================================== webhook do gateway
    /// <summary>O token do webhook JÁ FOI conferido pela rota. Aqui: o pagamento é de uma assinatura
    /// NOSSA (pelo id dela no gateway), e o valor é EXATAMENTE o contratado — senão nada se libera.
    /// Entrega repetida não paga duas vezes (a mensalidade já está paga).</summary>
    public async Task<ResultadoPagamento> ProcessarPagamentoAsync(AvisoDePagamento aviso, string? ip, CancellationToken ct)
    {
        if (aviso.Evento == EventoDePagamento.Outro || string.IsNullOrEmpty(aviso.IdAssinatura)) return ResultadoPagamento.Ignorado;

        await using var transacao = await db.Database.BeginTransactionAsync(ct);
        var assinatura = await db.AssinaturasClinica
            .FromSqlInterpolated($"select * from assinaturas_clinica where assinatura_no_gateway = {aviso.IdAssinatura} for update")
            .IgnoreQueryFilters().AsAsyncEnumerable().FirstOrDefaultAsync(ct);
        if (assinatura is null)
        {
            log.LogWarning("Pagamento de assinatura desconhecida ignorado.");
            return ResultadoPagamento.ReferenciaDesconhecida;
        }

        var cobranca = await db.Cobrancas.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.ClinicaId == assinatura.ClinicaId && c.IdNoGateway == aviso.IdPagamento, ct);
        if (cobranca?.Situacao == SituacaoCobranca.Paga) return ResultadoPagamento.JaProcessado;
        cobranca ??= RegistrarMensalidade(assinatura,
            new MensalidadeNoGateway(aviso.IdPagamento, aviso.ValorCentavos, aviso.Vencimento ?? default, aviso.UrlPagamento));
        cobranca.UrlPagamento ??= aviso.UrlPagamento;

        if (aviso.Evento == EventoDePagamento.Criado)
        {
            await db.SaveChangesAsync(ct);
            await transacao.CommitAsync(ct);
            return ResultadoPagamento.Ignorado;
        }

        if (aviso.ValorCentavos != assinatura.ValorContratadoCentavos || cobranca.ValorCentavos != aviso.ValorCentavos)
        {
            log.LogWarning("Pagamento recusado: valor não confere com o contratado da assinatura {AssinaturaId}.", assinatura.Id);
            ServicoTrilha.Registrar(db, relogio, assinatura.ClinicaId, null, AcoesTrilha.CobrancaRecusada,
                $"pagamento:{aviso.IdPagamento};esperado:{assinatura.ValorContratadoCentavos};veio:{aviso.ValorCentavos}", ip);
            await db.SaveChangesAsync(ct);
            await transacao.CommitAsync(ct);
            return ResultadoPagamento.ValorDivergente;
        }

        var agora = Agora;
        cobranca.Situacao = SituacaoCobranca.Paga;
        cobranca.PagaEm = agora;

        // Um mês a partir do que já estava pago (pagar adiantado não perde dias), ou de agora.
        var base_ = assinatura.PagoAte is { } pago && pago > agora ? pago : agora;
        assinatura.Situacao = SituacaoAssinatura.Ativa;
        assinatura.PilotoAte = null;
        assinatura.PagoAte = base_.AddMonths(1);
        assinatura.AtualizadoEm = agora;

        ServicoTrilha.Registrar(db, relogio, assinatura.ClinicaId, null, AcoesTrilha.CobrancaPaga,
            $"pagamento:{aviso.IdPagamento};valor:{aviso.ValorCentavos}", ip);
        await db.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);
        return ResultadoPagamento.Liberado;
    }
}

/// <summary>Cobrança desligada: assinar é recusa, nunca um link inventado.</summary>
public sealed class GatewayNaoConfigurado : IGatewayCobranca
{
    public Task<AssinaturaNoGateway> AssinarAsync(ClienteDeCobranca cliente, string referencia, int valorCentavos,
        string descricao, DateOnly primeiroVencimento, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task CancelarAssinaturaAsync(string idAssinatura, CancellationToken ct) =>
        throw new RegraDeNegocioException(ServicoPlanos.CobrancaDesligada, conflito: true);

    public Task AlterarValorAsync(string idAssinatura, int valorCentavos, CancellationToken ct) =>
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
        if (ajuste is { } a) return a;
        var (_, plano) = await DaClinicaAsync(db, clinicaId, ct);
        return plano?.LimiteConexoes ?? Clinica.LimiteConexoesPadrao;
    }

    /// <summary>Quantos profissionais ativos o plano da clínica permite (nulo = sem limite).</summary>
    public static async Task<int?> LimiteProfissionaisAsync(CareInDbContext db, long clinicaId, CancellationToken ct) =>
        (await DaClinicaAsync(db, clinicaId, ct)).Plano?.LimiteProfissionais;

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
