using System.Globalization;
using CareIn.Core;
using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== O PORTAL PÚBLICO =====================
///
/// `/agendar/&lt;slug&gt;`, sem login. A clínica vem do SLUG, nunca de token: a rota descarta qualquer
/// usuário que venha junto, e aqui a clínica do slug é assumida no `ContextoDeFundo` — daí para baixo
/// o filtro global protege como numa requisição autenticada, e o código de horários e de reserva é O
/// MESMO da recepção (mesma trava por profissional, mesma constraint: portal e recepção disputando o
/// horário, um só ganha).
///
/// O que é público: nome e contato da clínica, especialidades e profissionais ativos, e horários
/// livres. Nunca: paciente, motivo de bloqueio, se um telefone já tem cadastro. Clínica inexistente,
/// desativada ou com portal desligado respondem o MESMO 404.
///
/// O horário pedido tem de ser um dos que o portal ofereceria naquele dia (não basta estar livre:
/// 09:07 não é horário de agenda).
/// ======================================================================</summary>
public sealed class ServicoPortal(CareInDbContext db, ContextoDeFundo fundo, IContextoClinica contexto, ServicoConsultas consultas,
    LeitorDeAgenda leitor, TimeProvider relogio) : IServicoPortal
{
    /// <summary>Dias por pedido de horários (a tela pede uma semana por vez).</summary>
    public const int MaxDiasPorPedido = 7;

    /// <summary>Marcações futuras em aberto pelo portal por WhatsApp (a mãe marca pelos filhos; um
    /// robô não segura a agenda inteira com um número só).</summary>
    public const int MaxEmAbertoPorTelefone = 3;

    public async Task<PortalDaClinica> ObterAsync(string slug, CancellationToken ct)
    {
        var clinica = await AssumirAsync(slug, ct);
        var hoje = Hoje(clinica.FusoHorario);
        var profs = await ProfissionaisAsync(null, null, ct);
        var vinculos = await db.ProfissionaisEspecialidades.AsNoTracking().ToListAsync(ct);
        var usadas = vinculos.Where(v => profs.Any(p => p.Id == v.ProfissionalId)).Select(v => v.EspecialidadeId).ToHashSet();
        var especialidades = await db.Especialidades.AsNoTracking().Where(e => e.Ativa && usadas.Contains(e.Id))
            .OrderBy(e => e.Nome).Select(e => new EspecialidadePortal(e.Id, e.Nome)).ToListAsync(ct);
        var ativas = especialidades.Select(e => e.Id).ToHashSet();
        return new PortalDaClinica(clinica.Nome, clinica.Telefone, clinica.Endereco, Texto(hoje),
            Texto(hoje.AddDays(clinica.PortalDiasAFrente)), clinica.PortalExigeAprovacao, especialidades,
            profs.Select(p => new ProfissionalPortal(p.Id, p.Nome,
                vinculos.Where(v => v.ProfissionalId == p.Id && ativas.Contains(v.EspecialidadeId)).Select(v => v.EspecialidadeId)
                    .OrderBy(x => x).ToList())).ToList());
    }

    public async Task<HorariosPortal> HorariosAsync(string slug, string de, string? ate, long? profissionalId, long? especialidadeId,
        CancellationToken ct)
    {
        var clinica = await AssumirAsync(slug, ct);
        var hoje = Hoje(clinica.FusoHorario);
        var limite = hoje.AddDays(clinica.PortalDiasAFrente);
        var inicio = Data(de);
        var fim = ate is null ? inicio : Data(ate);
        if (fim < inicio) throw new RegraDeNegocioException("O fim do período vem antes do início.");
        if (fim.DayNumber - inicio.DayNumber >= MaxDiasPorPedido)
            throw new RegraDeNegocioException($"No máximo {MaxDiasPorPedido} dias por vez.");
        // Fora da janela do portal não há o que mostrar (passado ou além do horizonte): lista vazia.
        if (inicio < hoje) inicio = hoje;
        if (fim > limite) fim = limite;

        var profs = await ProfissionaisAsync(profissionalId, especialidadeId, ct);
        if (profissionalId is not null && profs.Count == 0) throw new NaoEncontradoException("Profissional não encontrado.");
        var porDia = new SortedDictionary<DateOnly, List<HorarioPortal>>();
        if (inicio <= fim)
            foreach (var p in profs)
                foreach (var (dia, slots) in await OfertaAsync(p.Id, inicio, fim, clinica.FusoHorario, ct, especialidadeId))
                {
                    if (!porDia.TryGetValue(dia, out var lista)) porDia[dia] = lista = [];
                    lista.AddRange(slots.Select(s => new HorarioPortal(p.Id, s.Inicio.ToString("HH:mm", CultureInfo.InvariantCulture))));
                }
        return new HorariosPortal(porDia.Select(d => new DiaPortal(Texto(d.Key),
            d.Value.OrderBy(h => h.Inicio, StringComparer.Ordinal).ThenBy(h => h.ProfissionalId).ToList())).ToList());
    }

    public async Task<MarcacaoPortal> MarcarAsync(string slug, PedidoPortal pedido, CancellationToken ct)
    {
        var clinica = await AssumirAsync(slug, ct);
        var nome = ServicoPacientes.NomeDoPaciente(pedido.Nome);
        if (string.IsNullOrWhiteSpace(pedido.Whatsapp))
            throw new RegraDeNegocioException("Informe o seu WhatsApp, com DDD.");
        var telefone = ServicoPacientes.Telefone(pedido.Whatsapp)!;
        if (!DateTime.TryParseExact(pedido.Inicio?.Trim(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var comeco))
            throw new RegraDeNegocioException("Horário inválido.");

        var prof = (await ProfissionaisAsync(pedido.ProfissionalId, pedido.EspecialidadeId, ct)).FirstOrDefault()
                   ?? throw new NaoEncontradoException("Profissional não encontrado.");
        var dia = DateOnly.FromDateTime(comeco);
        var hoje = Hoje(clinica.FusoHorario);
        var oferecido = dia >= hoje && dia <= hoje.AddDays(clinica.PortalDiasAFrente)
                        && (await OfertaAsync(prof.Id, dia, dia, clinica.FusoHorario, ct, pedido.EspecialidadeId))
                            .Any(d => d.Dia == dia && d.Slots.Any(s => s.Inicio == comeco));
        if (!oferecido) throw new RegraDeNegocioException("Esse horário não está mais disponível. Escolha outro.", conflito: true);

        var nova = await consultas.MarcarPeloPortalAsync(prof.Id, comeco.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            nome, telefone, clinica.PortalExigeAprovacao, MaxEmAbertoPorTelefone, ct);
        var local = HorarioDaClinica.ParaLocal(nova.Inicio, clinica.FusoHorario);
        return new MarcacaoPortal(clinica.Nome, prof.Nome, local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            local.ToString("HH:mm", CultureInfo.InvariantCulture), nova.Estado == EstadoConsulta.Solicitada, clinica.Telefone, clinica.Endereco);
    }

    // ==================================================================== remarcação pelo link
    public async Task<RemarcacaoPortal> LerRemarcacaoAsync(string slug, TokenRemarcacao t, CancellationToken ct)
    {
        var clinica = await AssumirAsync(slug, ct);
        var (_, consulta, prof) = await LinkValidoAsync(t.Token, ct);
        var local = HorarioDaClinica.ParaLocal(consulta.Inicio, clinica.FusoHorario);
        return new RemarcacaoPortal(prof.Id, prof.Nome, local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            local.ToString("HH:mm", CultureInfo.InvariantCulture));
    }

    /// <summary>Remarca a consulta do link para um horário que o portal ofereceria, com o MESMO
    /// profissional. A antiga vira remarcada e a nova nasce agendada (a consulta já era da clínica;
    /// não passa pela aprovação). O link vale uma vez.</summary>
    public async Task<MarcacaoPortal> RemarcarAsync(string slug, PedidoRemarcacaoPortal pedido, CancellationToken ct)
    {
        var clinica = await AssumirAsync(slug, ct);
        var (link, consulta, prof) = await LinkValidoAsync(pedido.Token, ct);
        if (!DateTime.TryParseExact(pedido.Inicio?.Trim(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var comeco))
            throw new RegraDeNegocioException("Horário inválido.");
        var dia = DateOnly.FromDateTime(comeco);
        var hoje = Hoje(clinica.FusoHorario);
        var oferecido = dia >= hoje && dia <= hoje.AddDays(clinica.PortalDiasAFrente)
                        && (await OfertaAsync(prof.Id, dia, dia, clinica.FusoHorario, ct))
                            .Any(d => d.Dia == dia && d.Slots.Any(s => s.Inicio == comeco));
        if (!oferecido) throw new RegraDeNegocioException("Esse horário não está mais disponível. Escolha outro.", conflito: true);

        var nova = await consultas.RemarcarPeloLinkAsync(consulta.Id, link.Id,
            comeco.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), ct);
        var local = HorarioDaClinica.ParaLocal(nova.Inicio, clinica.FusoHorario);
        return new MarcacaoPortal(clinica.Nome, prof.Nome, local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            local.ToString("HH:mm", CultureInfo.InvariantCulture), false, clinica.Telefone, clinica.Endereco);
    }

    /// <summary>O link existe nesta clínica, não foi usado, não venceu, e a consulta ainda está de pé.
    /// Qualquer outra coisa é o mesmo 404: o link não diz por que não vale.</summary>
    private async Task<(LinkRemarcacao Link, Consulta Consulta, Profissional Prof)> LinkValidoAsync(string? token, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var hash = string.IsNullOrWhiteSpace(token) || token.Length > 100 ? "" : ServicoRespostas.Hash(token.Trim());
        var achado = await (
                from l in db.LinksRemarcacao
                join c in db.Consultas on l.ConsultaId equals c.Id
                join p in db.Profissionais on c.ProfissionalId equals p.Id
                where l.TokenHash == hash && l.UsadoEm == null && l.ExpiraEm > agora && c.Inicio > agora
                      && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada)
                select new { l, c, p })
            .AsNoTracking().FirstOrDefaultAsync(ct);
        if (achado is null)
            throw new NaoEncontradoException("Este link de remarcação não vale mais. Fale com a clínica pelo WhatsApp.");
        return (achado.l, achado.c, achado.p);
    }

    // ==================================================================== apoio
    /// <summary>Acha a clínica pelo slug (sem filtro: ainda não há clínica no contexto) e a assume.
    /// Depois confere que o contexto É ela — se algum token tivesse passado, o filtro seria o da
    /// clínica do token, e o portal de uma mostraria a outra.</summary>
    private async Task<Clinica> AssumirAsync(string slug, CancellationToken ct)
    {
        var chave = slug?.Trim().ToLowerInvariant() ?? "";
        var clinica = chave.Length is > 0 and <= 60
            ? await db.Clinicas.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(c => c.Slug == chave && c.Ativa && c.PortalAtivo, ct)
            : null;
        if (clinica is null) throw new NaoEncontradoException("Agenda online não encontrada.");
        fundo.Assumir(clinica.Id);
        if (contexto.ClinicaId != clinica.Id)
            throw new InvalidOperationException("Portal com contexto de outra clínica: a rota não descartou o usuário.");
        return clinica;
    }

    private async Task<List<Profissional>> ProfissionaisAsync(long? profissionalId, long? especialidadeId, CancellationToken ct) =>
        await db.Profissionais.AsNoTracking()
            .Where(p => p.Ativo && (profissionalId == null || p.Id == profissionalId)
                        && (especialidadeId == null || db.ProfissionaisEspecialidades.Any(v =>
                            v.ProfissionalId == p.Id && v.EspecialidadeId == especialidadeId)))
            .OrderBy(p => p.Nome).ToListAsync(ct);

    /// <summary>Os mesmos horários da recepção (duração padrão do profissional), com a antecedência
    /// mínima da clínica.</summary>
    private async Task<IReadOnlyList<(DateOnly Dia, IReadOnlyList<IntervaloLocal> Slots)>> OfertaAsync(long profissionalId,
        DateOnly de, DateOnly ate, string fuso, CancellationToken ct, long? especialidadeId = null)
    {
        var (duracao, antecedencia, _) = await ServicoHorarios.ParametrosAsync(db, profissionalId, null, ct);
        var agora = HorarioDaClinica.ParaLocal(relogio.GetUtcNow().UtcDateTime, fuso);
        var dias = await leitor.DiasAsync(profissionalId, de, ate, fuso, ct, especialidadeId);
        var ocupados = await leitor.OcupadosAsync(profissionalId, de, ate, fuso, null, ct);
        return dias.Select(d => (d.Data, MotorDeSlots.Horarios(d.Livre, ocupados, duracao, agora, antecedencia))).ToList();
    }

    private DateOnly Hoje(string fuso) => DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(relogio.GetUtcNow().UtcDateTime, fuso));

    private static DateOnly Data(string? texto) =>
        DateOnly.TryParseExact(texto?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new RegraDeNegocioException("Data inválida. Use AAAA-MM-DD.");

    private static string Texto(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
