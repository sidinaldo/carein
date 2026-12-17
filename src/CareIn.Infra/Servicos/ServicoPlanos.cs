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
        if (d.PrecoAnualProfissionalAdicionalCentavos is { } aa && (aa <= 0 || d.PrecoAnualParcelaCentavos is null || d.ProfissionaisIncluidos is null))
            throw new RegraDeNegocioException("O adicional do anual é maior que zero e precisa do anual e dos profissionais incluídos.");
        plano.PrecoAnualProfissionalAdicionalCentavos = d.PrecoAnualProfissionalAdicionalCentavos;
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
            p.ProfissionaisIncluidos, p.PrecoProfissionalAdicionalCentavos, p.PrecoAnualParcelaCentavos, p.PrecoAnualProfissionalAdicionalCentavos);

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
            assinatura.Periodicidade = Periodicidade.Mensal;
            assinatura.CicloInicio = null;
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
            assinatura.ValorContratadoCentavos, plano.PrecoAnualProfissionalAdicionalCentavos, plano.ValorParcelaAnualCentavos(ativos),
            TextosPlanos.Periodicidade.Texto(assinatura.Periodicidade), 12 * plano.ValorParcelaAnualCentavos(ativos));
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
        linha.Periodicidade = tipo;
        linha.CicloInicio = null;
        linha.AdicionaisContratados = plano.Adicionais(ativos);
        linha.AdicionaisPagosNoCiclo = 0;
        linha.AtualizadoEm = Agora;
        if (noGateway.Primeira is { } m) RegistrarMensalidade(linha, m);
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
    /// valor novo (e as cobranças em aberto). Anual à vista: o profissional que ENTRA no meio do ano paga
    /// o adicional do anual (R$ 25/mês) dos meses que faltam, a partir do mês em que entrou, numa
    /// cobrança avulsa; o valor do próximo ano passa a contar com ele. Quem sai no meio do ano à vista não
    /// gera devolução (o ano dele já está pago; se a clínica cancelar, o acerto conta os meses dele).</summary>
    public async Task AjustarValorAsync(CancellationToken ct)
    {
        if (!CobrancaLigada) return;
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not { } id) return;
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        var adicionais = plano.Adicionais(ativos);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        var agora = Agora;

        if (linha.Periodicidade == Periodicidade.AnualAVista && linha.CicloInicio is { } inicio
            && adicionais > linha.AdicionaisPagosNoCiclo && plano.AdicionalAnualCentavos > 0 && linha.ClienteNoGateway is { } cliente)
        {
            var mes = AcertoDoAnual.MesDoCiclo(inicio, agora);
            var restantes = 12 - mes + 1;
            var novos = adicionais - linha.AdicionaisPagosNoCiclo;
            var valorAvulso = novos * plano.AdicionalAnualCentavos * restantes;
            var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso));
            var m = await gateway.CobrarAvulsoAsync(cliente, $"adicional-{linha.ClinicaId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}",
                valorAvulso, $"CareIn · {novos} profissional(is) adicional(is), {restantes} mês(es) do anual",
                hoje.AddDays(Math.Max(1, opcoesAsaas.DiasParaVencer)), ct);
            var c = RegistrarMensalidade(linha, m, TipoCobranca.AdicionalAnual);
            c.MesDoCiclo = mes; c.Meses = restantes; c.Adicionais = novos; c.Ciclo = linha.Ciclo;
            linha.AdicionaisPagosNoCiclo = adicionais;
            ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaCriada,
                $"adicional_anual:{m.IdNoGateway};valor:{valorAvulso};mes:{mes};meses:{restantes}", null);
            await db.SaveChangesAsync(ct);
        }

        var novo = ValorDaAssinatura(plano, linha.Periodicidade, ativos);
        if (novo == linha.ValorContratadoCentavos) return;
        await gateway.AlterarValorAsync(id, novo, ct);
        var antes = linha.ValorContratadoCentavos;
        linha.ValorContratadoCentavos = novo;
        linha.AdicionaisContratados = adicionais;
        linha.AtualizadoEm = agora;
        var tipoDaAssinatura = TipoDaAssinatura(linha.Periodicidade);
        foreach (var c in await db.Cobrancas.Where(c => c.Situacao == SituacaoCobranca.Pendente && c.Tipo == tipoDaAssinatura).ToListAsync(ct))
        {
            c.ValorCentavos = novo;
            c.Adicionais = adicionais;
        }
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.CobrancaValorAlterado,
            $"assinatura:{id};antes:{antes};depois:{novo};profissionais:{ativos}", null);
        await db.SaveChangesAsync(ct);
    }

    private static TipoCobranca TipoDaAssinatura(Periodicidade p) => p switch
    {
        Periodicidade.AnualParcelado => TipoCobranca.ParcelaAnual,
        Periodicidade.AnualAVista => TipoCobranca.Anuidade,
        _ => TipoCobranca.Mensalidade
    };

    // ==================================================================== cancelar (dono)
    public const string NadaACancelar = "A clínica não tem assinatura ativa para cancelar.";

    /// <summary>Simula o cancelamento: o que fica pago, até quando a clínica usa, e o acerto do anual.</summary>
    public async Task<CancelamentoDto> SimularCancelamentoAsync(CancellationToken ct)
    {
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is null) throw new RegraDeNegocioException(NadaACancelar, conflito: true);
        var (acerto, usaAte) = await CalcularAcertoAsync(assinatura, plano, ct);
        return CancelamentoDto(assinatura, acerto, usaAte, fuso, false);
    }

    /// <summary>Cancela a assinatura. Sem multa; a clínica usa até o fim do que já pagou e nada se apaga.
    /// Anual em 12x: as parcelas seguintes saem e o desconto dos meses usados vira UMA cobrança. Anual à
    /// vista: devolve o que foi pago além dos meses usados no preço mensal. Cada passo no gateway é gravado
    /// na hora, então repetir o pedido depois de uma falha não cobra nem devolve duas vezes.</summary>
    public async Task<CancelamentoDto> CancelarAsync(string? ip, CancellationToken ct)
    {
        if (!CobrancaLigada) throw new RegraDeNegocioException(CobrancaDesligada, conflito: true);
        var (assinatura, plano, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not { } idAssinatura) throw new RegraDeNegocioException(NadaACancelar, conflito: true);
        var linha = await db.AssinaturasClinica.FirstAsync(a => a.Id == assinatura.Id, ct);
        var (acerto, usaAte) = await CalcularAcertoAsync(linha, plano, ct);
        var agora = Agora;

        if (acerto.DevolverCentavos > 0)
        {
            var falta = acerto.DevolverCentavos;
            var pagas = await db.Cobrancas.Where(c => c.Situacao == SituacaoCobranca.Paga
                    && (c.Tipo == TipoCobranca.Anuidade || c.Tipo == TipoCobranca.AdicionalAnual) && c.Ciclo == linha.Ciclo)
                .OrderBy(c => c.Tipo == TipoCobranca.Anuidade ? 0 : 1).ThenByDescending(c => c.Id).ToListAsync(ct);
            foreach (var c in pagas)
            {
                var parte = Math.Min(falta, c.ValorCentavos - c.EstornadoCentavos);
                if (parte <= 0 || c.IdNoGateway is null) continue;
                await gateway.EstornarAsync(c.IdNoGateway, parte, ct);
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
            var c = RegistrarMensalidade(linha, m, TipoCobranca.AcertoDesconto);
            c.Meses = acerto.MesesUsados; c.Ciclo = linha.Ciclo;
            await db.SaveChangesAsync(ct);
        }

        await gateway.CancelarAssinaturaAsync(idAssinatura, ct);
        foreach (var c in await db.Cobrancas.Where(c => c.Situacao == SituacaoCobranca.Pendente
                     && c.Tipo != TipoCobranca.AcertoDesconto && c.Tipo != TipoCobranca.AdicionalAnual).ToListAsync(ct))
            c.Situacao = SituacaoCobranca.Cancelada;
        linha.Situacao = SituacaoAssinatura.Cancelada;
        linha.PagoAte = usaAte;
        linha.AssinaturaNoGateway = null;
        linha.ValorContratadoCentavos = null;
        linha.AtualizadoEm = agora;
        ServicoTrilha.Registrar(db, relogio, linha.ClinicaId, contexto.UsuarioId, AcoesTrilha.PlanoCancelado,
            $"assinatura:{idAssinatura};periodicidade:{TextosPlanos.Periodicidade.Texto(linha.Periodicidade)};meses_usados:{acerto.MesesUsados};"
            + $"cobrar:{acerto.CobrarCentavos};devolver:{acerto.DevolverCentavos}", ip);
        await db.SaveChangesAsync(ct);
        return CancelamentoDto(linha, acerto, usaAte, fuso, true);
    }

    private async Task<(Acerto, DateTime?)> CalcularAcertoAsync(AssinaturaClinica a, Plano plano, CancellationToken ct)
    {
        if (a.Periodicidade == Periodicidade.Mensal || a.CicloInicio is not { } inicio)
            return (new Acerto(0, 0, 0, 0, 0), a.PagoAte);
        var pagos = (await db.Cobrancas.AsNoTracking()
                .Where(c => c.Situacao == SituacaoCobranca.Paga && c.AssinaturaId == a.Id && c.Ciclo == a.Ciclo && c.MesDoCiclo != null)
                .ToListAsync(ct))
            .Select(c => new PagoNoCiclo(c.Tipo, c.MesDoCiclo!.Value, c.Meses, c.Adicionais, c.ValorCentavos - c.EstornadoCentavos))
            .ToList();
        var mes = AcertoDoAnual.MesDoCiclo(inicio, Agora);
        var acerto = AcertoDoAnual.Calcular(a.Periodicidade, plano.PrecoMensalCentavos ?? 0, plano.AdicionalMensalCentavos, pagos, mes);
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
    private Cobranca RegistrarMensalidade(AssinaturaClinica a, MensalidadeNoGateway m, TipoCobranca? tipo = null)
    {
        var t = tipo ?? TipoDaAssinatura(a.Periodicidade);
        var c = new Cobranca
        {
            ClinicaId = a.ClinicaId, AssinaturaId = a.Id, PlanoId = a.PlanoId, ValorCentavos = m.ValorCentavos,
            Referencia = m.IdNoGateway, IdNoGateway = m.IdNoGateway, UrlPagamento = m.UrlPagamento,
            VenceEm = m.Vencimento == default ? null : m.Vencimento, CriadaEm = Agora,
            Tipo = t, Meses = t == TipoCobranca.Anuidade ? 12 : 1, Adicionais = a.AdicionaisContratados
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
                .FromSqlInterpolated($"select * from assinaturas_clinica where assinatura_no_gateway = {aviso.IdAssinatura} for update")
                .IgnoreQueryFilters().AsAsyncEnumerable().FirstOrDefaultAsync(ct);
            cobranca = assinatura is null ? null : await db.Cobrancas.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.ClinicaId == assinatura.ClinicaId && c.IdNoGateway == aviso.IdPagamento, ct);
        }
        else
        {
            // Avulsa: só vale se fomos nós que a criamos (ela já existe aqui, com o valor certo).
            var avulsa = await db.Cobrancas.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.IdNoGateway == aviso.IdPagamento && (c.Tipo == TipoCobranca.AdicionalAnual || c.Tipo == TipoCobranca.AcertoDesconto))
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
        cobranca ??= RegistrarMensalidade(assinatura,
            new MensalidadeNoGateway(aviso.IdPagamento, aviso.ValorCentavos, aviso.Vencimento ?? default, aviso.UrlPagamento));
        cobranca.UrlPagamento ??= aviso.UrlPagamento;

        if (aviso.Evento == EventoDePagamento.Criado)
        {
            await db.SaveChangesAsync(ct);
            await transacao.CommitAsync(ct);
            return ResultadoPagamento.Ignorado;
        }

        var avulsaDoAnual = cobranca.Tipo is TipoCobranca.AdicionalAnual or TipoCobranca.AcertoDesconto;
        var esperado = avulsaDoAnual ? cobranca.ValorCentavos : assinatura.ValorContratadoCentavos;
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
