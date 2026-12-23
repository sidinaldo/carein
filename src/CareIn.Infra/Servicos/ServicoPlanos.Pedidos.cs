using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== PEDIDO DE PLANO ("QUERO CONTRATAR") =====================
///
/// A clínica no piloto não assina sozinha: alguém precisa pô-la num plano pago antes. O dono escolhe um
/// plano à venda e pede; o operador vê o que muda e troca o plano (é a troca que atende o pedido) ou
/// recusa com um motivo, que o dono lê. Pedir não muda plano, não cobra e não para nada.
/// ==========================================================================================</summary>
public sealed partial class ServicoPlanos
{
    /// <summary>Por quanto tempo a recusa continua na tela do dono.</summary>
    private static readonly TimeSpan RecusaAparece = TimeSpan.FromDays(30);

    public const string JaAssina = "A clínica já tem assinatura: troque de plano nas opções desta tela.";
    public const string PedidoJaAberto = "Já há um pedido em análise. Cancele-o antes de pedir outro plano.";

    // ==================================================================== dono
    public async Task<VendaDePlanosDto> VendaAsync(CancellationToken ct)
    {
        var (assinatura, atual, fuso) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not null) return new VendaDePlanosDto(false, [], null);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        var planos = await db.Planos.AsNoTracking().Where(p => p.Ativo && p.VisivelNaVenda && p.Id != atual.Id).ToListAsync(ct);
        var opcoes = planos.Where(p => p.AVenda)
            .Select(p => new { p, motivo = MotivoAcimaDoTeto(p, ativos) })
            .Select(x => new OpcaoDeVendaDto(x.p.Id, x.p.Nome, x.p.Descricao, x.p.ValorMensalCentavos(ativos)!.Value,
                x.p.ValorParcelaAnualCentavos(ativos), x.p.WhatsappOficial, x.p.LimiteConexoes, x.p.LimiteProfissionais,
                x.p.ProfissionaisIncluidos, x.p.PrecoProfissionalAdicionalCentavos, x.motivo is null, x.motivo))
            .OrderBy(x => x.ValorMensalCentavos).ToList();

        var ultimo = await (from x in db.PedidosDePlano.AsNoTracking()
                            join p in db.Planos.AsNoTracking() on x.PlanoId equals p.Id
                            orderby x.CriadoEm descending, x.Id descending
                            select new { x, p.Nome }).FirstOrDefaultAsync(ct);
        var mostra = ultimo is not null && (ultimo.x.Situacao == SituacaoPedidoPlano.Pendente
            || (ultimo.x.Situacao == SituacaoPedidoPlano.Recusado && Agora - ultimo.x.ResolvidoEm < RecusaAparece));
        return new VendaDePlanosDto(true, opcoes, !mostra ? null
            : new PedidoDoDonoDto(ultimo!.x.PlanoId, ultimo.Nome, TextosPlanos.SituacaoPedido.Texto(ultimo.x.Situacao),
                Hora(ultimo.x.CriadoEm, fuso)!, ultimo.x.Resposta));
    }

    public async Task<VendaDePlanosDto> PedirPlanoAsync(NovoPedidoDePlano pedido, string? ip, CancellationToken ct)
    {
        var (assinatura, atual, _) = await DoContextoAsync(ct);
        if (assinatura.AssinaturaNoGateway is not null) throw new RegraDeNegocioException(JaAssina, conflito: true);
        var plano = await db.Planos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pedido.PlanoId, ct);
        if (plano is null || !plano.AVenda) throw new NaoEncontradoException("Plano não encontrado.");
        if (plano.Id == atual.Id) throw new RegraDeNegocioException("A clínica já está neste plano.", conflito: true);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo, ct);
        if (MotivoAcimaDoTeto(plano, ativos) is { } motivo) throw new RegraDeNegocioException(motivo, conflito: true);
        var observacao = TextoOpcional(pedido.Observacao, PedidoDePlano.MaxObservacao, "A observação");
        if (await db.PedidosDePlano.AnyAsync(x => x.Situacao == SituacaoPedidoPlano.Pendente, ct))
            throw new RegraDeNegocioException(PedidoJaAberto, conflito: true);

        db.PedidosDePlano.Add(new PedidoDePlano
        {
            ClinicaId = contexto.ClinicaId, PlanoId = plano.Id, UsuarioId = contexto.UsuarioId,
            Observacao = observacao, CriadoEm = Agora
        });
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PlanoPedido,
            $"plano:{plano.Codigo}", ip);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dois cliques ao mesmo tempo: o índice único deixou passar só um.
            throw new RegraDeNegocioException(PedidoJaAberto, conflito: true);
        }
        return await VendaAsync(ct);
    }

    public async Task<VendaDePlanosDto> CancelarPedidoAsync(string? ip, CancellationToken ct)
    {
        var aberto = await db.PedidosDePlano.FirstOrDefaultAsync(x => x.Situacao == SituacaoPedidoPlano.Pendente, ct);
        if (aberto is null) return await VendaAsync(ct);
        aberto.Situacao = SituacaoPedidoPlano.Cancelado;
        aberto.ResolvidoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, aberto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PedidoDePlanoCancelado, $"pedido:{aberto.Id}", ip);
        await db.SaveChangesAsync(ct);
        return await VendaAsync(ct);
    }

    // ==================================================================== operador (sem clínica no contexto)
    public async Task<IReadOnlyList<PedidoDoOperadorDto>> PedidosAsync(CancellationToken ct)
    {
        var base_ = db.PedidosDePlano.IgnoreQueryFilters().AsNoTracking();
        var pendentes = await base_.Where(x => x.Situacao == SituacaoPedidoPlano.Pendente).OrderBy(x => x.CriadoEm).ToListAsync(ct);
        var resolvidos = await base_.Where(x => x.Situacao != SituacaoPedidoPlano.Pendente).OrderByDescending(x => x.ResolvidoEm).Take(20).ToListAsync(ct);
        var pedidos = pendentes.Concat(resolvidos).ToList();
        var clinicaIds = pedidos.Select(x => x.ClinicaId).Distinct().ToList();
        var usuarioIds = pedidos.Select(x => x.UsuarioId).Distinct().ToList();

        var clinicas = await db.Clinicas.IgnoreQueryFilters().AsNoTracking().Where(c => clinicaIds.Contains(c.Id))
            .Select(c => new
            {
                c.Id, c.Nome, c.FusoHorario,
                Ativos = db.Profissionais.IgnoreQueryFilters().Count(p => p.ClinicaId == c.Id && p.Ativo),
                PlanoId = db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.Id).Select(a => (long?)a.PlanoId).FirstOrDefault()
            }).ToDictionaryAsync(c => c.Id, ct);
        var usuarios = await db.Usuarios.IgnoreQueryFilters().AsNoTracking()
            .Where(u => usuarioIds.Contains(u.Id) && clinicaIds.Contains(u.ClinicaId))
            .Select(u => new { u.Id, u.Nome, u.Email }).ToDictionaryAsync(u => u.Id, ct);
        var planos = await db.Planos.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);

        return pedidos.Select(x =>
        {
            var c = clinicas[x.ClinicaId];
            var p = planos[x.PlanoId];
            var u = usuarios[x.UsuarioId];
            return new PedidoDoOperadorDto(x.Id, c.Id, c.Nome, c.PlanoId is { } atual ? planos[atual].Nome : null, p.Id, p.Nome,
                p.ValorMensalCentavos(c.Ativos), c.Ativos, u.Nome, u.Email, x.Observacao, TextosPlanos.SituacaoPedido.Texto(x.Situacao),
                Hora(x.CriadoEm, c.FusoHorario)!, Hora(x.ResolvidoEm, c.FusoHorario), x.Resposta);
        }).ToList();
    }

    public async Task RecusarPedidoAsync(long pedidoId, string? motivo, string? ip, CancellationToken ct)
    {
        var resposta = TextoOpcional(motivo, PedidoDePlano.MaxResposta, "O motivo")
                       ?? throw new RegraDeNegocioException("Diga o motivo da recusa: o dono da clínica vai ler.");
        var pedido = await db.PedidosDePlano.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == pedidoId, ct)
                     ?? throw new NaoEncontradoException("Pedido não encontrado.");
        if (pedido.Situacao != SituacaoPedidoPlano.Pendente)
            throw new RegraDeNegocioException("Este pedido já foi resolvido.", conflito: true);
        pedido.Situacao = SituacaoPedidoPlano.Recusado;
        pedido.Resposta = resposta;
        pedido.ResolvidoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, pedido.ClinicaId, null, AcoesTrilha.PedidoDePlanoRecusado, $"pedido:{pedido.Id};motivo:{resposta}", ip);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A clínica foi para o plano que pediu: o pedido está atendido. Outro plano não resolve o pedido.</summary>
    private async Task AtenderPedidoAsync(long clinicaId, long planoId, CancellationToken ct)
    {
        var pedido = await db.PedidosDePlano.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.ClinicaId == clinicaId && x.PlanoId == planoId && x.Situacao == SituacaoPedidoPlano.Pendente, ct);
        if (pedido is null) return;
        pedido.Situacao = SituacaoPedidoPlano.Atendido;
        pedido.ResolvidoEm = Agora;
    }

    private static string? MotivoAcimaDoTeto(Plano p, int ativos) =>
        p.LimiteProfissionais is { } teto && ativos > teto
            ? $"Vai até {teto} profissionais ativos, e a clínica tem {ativos}." : null;

    private static string? TextoOpcional(string? texto, int maximo, string nome)
    {
        var t = string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
        return t is null || t.Length <= maximo ? t : throw new RegraDeNegocioException($"{nome} vai até {maximo} caracteres.");
    }
}
