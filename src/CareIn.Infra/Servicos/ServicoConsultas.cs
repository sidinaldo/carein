using System.Globalization;
using CareIn.Core;
using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== A RESERVA (ANTI-DUPLO) =====================
///
/// Duas camadas. A primeira é a conferência de sempre (`MotorDeSlots.Conflitos`), que explica o
/// motivo à recepção. A segunda é a que GARANTE: a exclusion constraint `ex_consultas_sem_sobreposicao`
/// no banco. Dois cliques no mesmo horário passam juntos pela conferência; no INSERT, o segundo espera
/// o primeiro e é recusado (23P01), e aqui vira 409 "o horário acabou de ser ocupado". Sem lock na
/// aplicação, sem janela de corrida.
///
/// Encaixe forçado: só com o gesto `forcar_encaixe`, só quando há conflito, nunca no passado, e vai
/// para a trilha com quem forçou e por cima de quê. Mudança de estado usa `xmin` (concorrência
/// otimista): dois atendentes mexendo na mesma consulta, o segundo recebe 409 em vez de sobrescrever.
///
/// A recepção marca sem a antecedência mínima (ela é para o autoagendamento do paciente, Fase 3).
/// ======================================================================</summary>
public sealed class ServicoConsultas(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, LeitorDeAgenda leitor,
    IAvisosAoVivo avisos) : IServicoConsultas
{
    public const int MaxDiasNaLista = 42;
    public const int MaxObservacao = 500;
    public const int MaxMotivo = 200;
    public const int MaxPrazoRetorno = 730;

    // ==================================================================== leitura
    public async Task<IReadOnlyList<ConsultaDto>> ListarAsync(string de, string? ate, long? profissionalId, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var inicio = Data(de);
        var fim = ate is null ? inicio : Data(ate);
        if (fim < inicio) throw new RegraDeNegocioException("O fim do período vem antes do início.");
        if (fim.DayNumber - inicio.DayNumber >= MaxDiasNaLista)
            throw new RegraDeNegocioException($"No máximo {MaxDiasNaLista} dias por consulta.");
        var inicioUtc = HorarioDaClinica.ParaUtc(inicio.ToDateTime(TimeOnly.MinValue), fuso);
        var fimUtc = HorarioDaClinica.ParaUtc(fim.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso);

        var consultas = await db.Consultas.AsNoTracking()
            .Where(c => c.Inicio < fimUtc && c.Fim > inicioUtc && (profissionalId == null || c.ProfissionalId == profissionalId))
            .OrderBy(c => c.Inicio).ThenBy(c => c.Id).ToListAsync(ct);
        return await DtosAsync(consultas, fuso, ct);
    }

    public async Task<ConsultaDetalhe> ObterAsync(long id, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var c = await db.Consultas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        var eventos = await db.ConsultasEventos.AsNoTracking().Where(e => e.ConsultaId == id)
            .OrderBy(e => e.Quando).ThenBy(e => e.Id).ToListAsync(ct);
        var usuarios = eventos.Where(e => e.UsuarioId != null).Select(e => e.UsuarioId!.Value).Distinct().ToList();
        var nomes = await db.Usuarios.AsNoTracking().Where(u => usuarios.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Nome, ct);
        return new ConsultaDetalhe((await DtosAsync([c], fuso, ct))[0], eventos.Select(e => new EventoConsultaDto(
            e.De is { } d ? EstadosDaConsulta.Nome(d) : null, EstadosDaConsulta.Nome(e.Para), e.Motivo,
            e.UsuarioId is { } u && nomes.TryGetValue(u, out var n) ? n : null,
            HoraLocal(e.Quando, fuso), TextosConsulta.CanalEvento.Texto(e.Canal))).ToList(), await ServicoLembretes.DaConsultaAsync(db, id, fuso, ct),
            await AcoesAsync(c, fuso, ct), await ConversaDoPacienteAsync(c.PacienteId, ct));
    }

    /// <summary>As mesmas regras das rotas de ação, perguntadas antes: o painel mostra só o que passaria.</summary>
    private async Task<AcoesDaConsulta> AcoesAsync(Consulta c, string fuso, CancellationToken ct)
    {
        var agora = Agora();
        var agenda = contexto.Pode(Permissao.Agendar);
        var proprio = agenda || await db.Profissionais.AsNoTracking().Where(p => p.Id == c.ProfissionalId)
            .Select(p => p.UsuarioId).FirstOrDefaultAsync(ct) is { } u && u == contexto.UsuarioId;
        bool Pode(EstadoConsulta para) => EstadosDaConsulta.Recusa(c.Estado, para, c.Inicio, agora) is null;
        var aChegar = c.Estado is EstadoConsulta.Agendada or EstadoConsulta.Confirmada;
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso)) == DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(c.Inicio, fuso));
        var chamar = proprio && c.Estado == EstadoConsulta.Aguardando;
        var travadaPor = chamar
            ? (await leitor.ChamadasTravadasAsync(agora, fuso, ct, c.ProfissionalId)).GetValueOrDefault(c.ProfissionalId)
            : null;
        return new AcoesDaConsulta(
            Aprovar: agenda && c.Estado == EstadoConsulta.Solicitada,
            Confirmar: agenda && c.Estado == EstadoConsulta.Agendada,
            Chegou: agenda && aChegar && hoje,
            Chamar: chamar && travadaPor is null,
            DesfazerChegada: agenda && c.Estado == EstadoConsulta.Aguardando,
            Encerrar: proprio && c.Estado is EstadoConsulta.Aguardando or EstadoConsulta.EmAtendimento,
            Atendida: agenda && aChegar && Pode(EstadoConsulta.Atendida),
            Faltou: agenda && aChegar && Pode(EstadoConsulta.Faltou),
            Remarcar: agenda && aChegar,
            Cancelar: agenda && (aChegar || c.Estado == EstadoConsulta.Solicitada),
            MarcarDeNovo: agenda && c.Estado is EstadoConsulta.Cancelada or EstadoConsulta.Faltou,
            ChamadaTravadaPor: travadaPor);
    }

    /// <summary>A conversa é da recepção (decisão da Fase 1): quem não atende conversas não recebe nem o id.</summary>
    private async Task<long?> ConversaDoPacienteAsync(long pacienteId, CancellationToken ct)
    {
        if (!contexto.Pode(Permissao.AtenderConversas)) return null;
        var telefone = await db.Pacientes.AsNoTracking().Where(p => p.Id == pacienteId).Select(p => p.Telefone).FirstOrDefaultAsync(ct);
        if (telefone is null) return null;
        return await db.Conversas.AsNoTracking().Where(v => v.TelefoneChave == telefone)
            .OrderByDescending(v => v.UltimaMensagemEm).Select(v => (long?)v.Id).FirstOrDefaultAsync(ct);
    }

    // ==================================================================== marcar
    public async Task<ConsultaDto> MarcarAsync(NovaConsulta n, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var nova = await MarcarNaTransacaoAsync(n, ct);
        await tx.CommitAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, nova.ProfissionalId);
        return (await DtosAsync([nova], await leitor.FusoAsync(ct), ct))[0];
    }

    /// <summary>Quem chama abre e fecha a transação, e avisa a agenda depois do commit.</summary>
    internal async Task<Consulta> MarcarNaTransacaoAsync(NovaConsulta n, CancellationToken ct)
    {
        var observacao = Opcional(n.Observacao, MaxObservacao, "A observação");
        long? pacienteId = n.PacienteId;
        if (n.RetornoDeId is { } origemRetorno)
        {
            var original = await db.Consultas.AsNoTracking().Where(c => c.Id == origemRetorno)
                .Select(c => new { c.PacienteId }).FirstOrDefaultAsync(ct)
                ?? throw new NaoEncontradoException("Consulta de origem do retorno não encontrada.");
            if (pacienteId is { } p && p != original.PacienteId)
                throw new RegraDeNegocioException("O retorno é do mesmo paciente da consulta de origem.");
            pacienteId = original.PacienteId;
        }

        var paciente = await PacienteAsync(pacienteId, n.Paciente, ct);
        var nova = await ReservarAsync(n.ProfissionalId, paciente.Id, n.TipoConsultaId, n.Inicio, n.ForcarEncaixe, null, ct, especialidadeId: n.EspecialidadeId, preencher: c =>
        {
            c.Observacao = observacao;
            c.RetornoDeId = n.RetornoDeId;
        });
        db.ConsultasEventos.Add(Evento(nova.Id, null, EstadoConsulta.Agendada, n.RetornoDeId is { } r ? $"retorno da consulta #{r}" : null));
        Trilha(AcoesTrilha.ConsultaMarcada, $"consulta:{nova.Id}");
        await ServicoLembretes.PlanejarAsync(db, nova, await leitor.FusoAsync(ct), Agora(), ct);
        await db.SaveChangesAsync(ct);
        return nova;
    }

    // ==================================================================== remarcar
    /// <summary>Não edita: a original vira `remarcada` e nasce a nova, ligada a ela (`OrigemId`). Na
    /// MESMA transação — a original libera o lugar dela antes da nova ocupar, então remarcar para
    /// meia hora depois no mesmo profissional não conflita com ela própria.</summary>
    public async Task<ConsultaDto> RemarcarAsync(long id, Remarcacao r, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var feito = await RemarcarNaTransacaoAsync(id, r, ct);
        await tx.CommitAsync(ct);
        await AvisarRemarcacaoAsync(feito);
        return feito.Nova;
    }

    private sealed record Remarcada(long Id, long ProfissionalAntigo, ConsultaDto Nova);

    private async Task AvisarRemarcacaoAsync(Remarcada r)
    {
        await avisos.AgendaMudouAsync(contexto.ClinicaId, r.ProfissionalAntigo);
        if (r.Nova.ProfissionalId != r.ProfissionalAntigo) await avisos.AgendaMudouAsync(contexto.ClinicaId, r.Nova.ProfissionalId);
    }

    /// <summary>O corpo da remarcação, dentro da transação de quem chama.</summary>
    private async Task<Remarcada> RemarcarNaTransacaoAsync(long id, Remarcacao r, CancellationToken ct)
    {
        var motivo = Opcional(r.Motivo, MaxMotivo, "O motivo");
        var antiga = await db.Consultas.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NaoEncontradoException();
        var agora = Agora();
        if (EstadosDaConsulta.Recusa(antiga.Estado, EstadoConsulta.Remarcada, antiga.Inicio, agora) is { } recusa)
            throw new RegraDeNegocioException(recusa, conflito: true);

        var de = antiga.Estado;
        antiga.Estado = EstadoConsulta.Remarcada;
        antiga.AtualizadoEm = agora;
        db.ConsultasEventos.Add(Evento(antiga.Id, de, EstadoConsulta.Remarcada, motivo));
        await SalvarConcorrenteAsync(ct);

        var nova = await ReservarAsync(r.ProfissionalId ?? antiga.ProfissionalId, antiga.PacienteId,
            r.ProfissionalId is null || r.ProfissionalId == antiga.ProfissionalId ? r.TipoConsultaId ?? antiga.TipoConsultaId : r.TipoConsultaId,
            r.Inicio, r.ForcarEncaixe, antiga.Id, ct, c =>
            {
                c.Observacao = antiga.Observacao;
                c.OrigemId = antiga.Id;
                c.RetornoDeId = antiga.RetornoDeId;
                c.RetornoAte = antiga.RetornoAte;
            });
        db.ConsultasEventos.Add(Evento(nova.Id, null, EstadoConsulta.Agendada, $"remarcada da consulta #{antiga.Id}"));
        Trilha(AcoesTrilha.ConsultaRemarcada, $"consulta:{antiga.Id}->{nova.Id}");
        await ServicoLembretes.DescartarPendentesAsync(db, antiga.Id, "A consulta foi remarcada.", agora, ct);
        await ServicoLembretes.PlanejarAsync(db, nova, await leitor.FusoAsync(ct), agora, ct);
        await ServicoListaEspera.AbrirVagaAsync(db, antiga, agora, ct);
        await db.SaveChangesAsync(ct);
        return new Remarcada(nova.Id, antiga.ProfissionalId, (await DtosAsync([nova], await leitor.FusoAsync(ct), ct))[0]);
    }

    /// <summary>O paciente remarcando pelo link do portal (bloco 3): a mesma remarcação da recepção,
    /// sem encaixe, com o canal portal, e o link gasto na MESMA transação — ele vale uma vez.</summary>
    internal async Task<Consulta> RemarcarPeloLinkAsync(long id, long linkId, string inicio, CancellationToken ct)
    {
        CanalDoEvento = CanalEvento.Portal;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var gasto = await db.LinksRemarcacao.Where(l => l.Id == linkId && l.UsadoEm == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsadoEm, Agora()), ct);
        if (gasto == 0) throw new NaoEncontradoException("Este link de remarcação não vale mais. Fale com a clínica pelo WhatsApp.");
        var feito = await RemarcarNaTransacaoAsync(id, new Remarcacao(inicio, null, null, "Pelo link do WhatsApp.", false), ct);
        await tx.CommitAsync(ct);
        await AvisarRemarcacaoAsync(feito);
        return await db.Consultas.AsNoTracking().FirstAsync(c => c.Id == feito.Id, ct);
    }

    /// <summary>O paciente da lista de espera ficando com a vaga (bloco 4): a mesma reserva da
    /// recepção — mesma trava, mesma constraint — sem encaixe. `naMesmaTransacao` fecha a oferta, a
    /// vaga e a entrada junto com a consulta: ou tudo, ou nada.</summary>
    internal async Task<Consulta> MarcarDaListaAsync(long profissionalId, long pacienteId, long? tipoConsultaId, DateTime inicioUtc,
        string motivo, Func<Consulta, Task> naMesmaTransacao, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var fuso = await leitor.FusoAsync(ct);
        var inicio = HorarioDaClinica.ParaLocal(inicioUtc, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
        var nova = await ReservarAsync(profissionalId, pacienteId, tipoConsultaId, inicio, false, null, ct,
            c => c.Canal = CanalConsulta.Lista);
        db.ConsultasEventos.Add(Evento(nova.Id, null, EstadoConsulta.Agendada, motivo));
        Trilha(AcoesTrilha.ConsultaMarcadaPelaLista, $"consulta:{nova.Id}");
        await ServicoLembretes.PlanejarAsync(db, nova, fuso, Agora(), ct);
        await naMesmaTransacao(nova);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, nova.ProfissionalId);
        return nova;
    }

    // ==================================================================== estado
    public async Task<ConsultaDto> MudarEstadoAsync(long id, MudancaDeEstado m, CancellationToken ct)
    {
        var para = TextosConsulta.Estado.DoTexto(m.Estado?.Trim().ToLowerInvariant())
                   ?? throw new RegraDeNegocioException("Estado desconhecido. Use confirmada, cancelada, faltou ou atendida.");
        if (para == EstadoConsulta.Remarcada)
            throw new RegraDeNegocioException("Para remarcar, use remarcar: ele cria a consulta nova no horário escolhido.");
        if (para == EstadoConsulta.Solicitada)
            throw new RegraDeNegocioException("Só a agenda online cria pedido de marcação.");
        if (para == EstadoConsulta.Aguardando)
            throw new RegraDeNegocioException("Para registrar a chegada, use o check-in.");
        if (para == EstadoConsulta.EmAtendimento)
            throw new RegraDeNegocioException("Para chamar o paciente, use chamar.");
        var motivo = Opcional(m.Motivo, MaxMotivo, "O motivo");

        var c = await db.Consultas.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        // "agendada" só como APROVAÇÃO de um pedido do portal; o resto nunca volta a agendada.
        if (para == EstadoConsulta.Agendada && c.Estado != EstadoConsulta.Solicitada)
            throw new RegraDeNegocioException("Uma consulta não volta a agendada.");
        if (c.Estado == EstadoConsulta.Aguardando && para == EstadoConsulta.Confirmada)
            throw new RegraDeNegocioException("O paciente já chegou. Se foi engano, desfaça a chegada.", conflito: true);
        var agora = Agora();
        if (EstadosDaConsulta.Recusa(c.Estado, para, c.Inicio, agora) is { } recusa)
            throw new RegraDeNegocioException(recusa, conflito: true);

        var de = c.Estado;
        c.Estado = para;
        c.AtualizadoEm = agora;
        db.ConsultasEventos.Add(Evento(c.Id, de, para, motivo));
        Trilha(de == EstadoConsulta.Solicitada
                ? (para == EstadoConsulta.Agendada ? AcoesTrilha.PedidoDoPortalAprovado : AcoesTrilha.PedidoDoPortalRecusado)
                : AcoesTrilha.ConsultaEstadoAlterado,
            $"consulta:{c.Id}:{EstadosDaConsulta.Nome(para)}");
        if (de == EstadoConsulta.Solicitada && para == EstadoConsulta.Agendada)
            await ServicoLembretes.PlanejarAsync(db, c, await leitor.FusoAsync(ct), agora, ct);
        // O horário que vagou vai para a lista de espera (bloco 4), na mesma transação.
        if (para == EstadoConsulta.Cancelada) await ServicoListaEspera.AbrirVagaAsync(db, c, agora, ct);
        await SalvarConcorrenteAsync(ct);
        if (para is EstadoConsulta.Cancelada or EstadoConsulta.Faltou or EstadoConsulta.Atendida)
            await ServicoLembretes.DescartarPendentesAsync(db, c.Id, $"A consulta está {EstadosDaConsulta.Nome(para)}.", agora, ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, c.ProfissionalId);
        // Quem já foi chamado aparece na TV: mudar o estado dele muda a TV.
        if (c.ChamadoEm is not null || de is EstadoConsulta.Aguardando) await avisos.TvMudouAsync(contexto.ClinicaId);
        return (await DtosAsync([c], await leitor.FusoAsync(ct), ct))[0];
    }

    // ==================================================================== retorno
    /// <summary>Quem agenda, ou o PRÓPRIO profissional da consulta (o médico ligado a ela pelo login).
    /// Médico de outra agenda, não.</summary>
    public async Task<ConsultaDto> IndicarRetornoAsync(long id, IndicacaoDeRetorno i, CancellationToken ct)
    {
        if (i.PrazoDias is < 1 or > MaxPrazoRetorno)
            throw new RegraDeNegocioException($"O prazo do retorno vai de 1 a {MaxPrazoRetorno} dias.");
        var c = await db.Consultas.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        await ExigirAgendarOuProfissionalAsync(c, "Só quem agenda ou o profissional da consulta indica o retorno.", ct);
        if (c.Estado is EstadoConsulta.Cancelada or EstadoConsulta.Remarcada or EstadoConsulta.Faltou)
            throw new RegraDeNegocioException($"Consulta {EstadosDaConsulta.Nome(c.Estado)} não tem retorno.", conflito: true);

        var fuso = await leitor.FusoAsync(ct);
        c.RetornoAte = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(c.Inicio, fuso)).AddDays(i.PrazoDias);
        c.AtualizadoEm = Agora();
        Trilha(AcoesTrilha.RetornoIndicado, $"consulta:{c.Id}:{i.PrazoDias}d");
        await SalvarConcorrenteAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, c.ProfissionalId);
        return (await DtosAsync([c], fuso, ct))[0];
    }

    // ==================================================================== sala de espera (Fase 4)
    /// <summary>Chegou: só no DIA da consulta (no fuso da clínica), de agendada ou confirmada. Os
    /// lembretes que ainda iam sair perdem o sentido e são descartados.</summary>
    public async Task<ConsultaDto> CheckInAsync(long id, CancellationToken ct)
    {
        var c = await db.Consultas.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        var fuso = await leitor.FusoAsync(ct);
        var agora = Agora();
        if (c.Estado is EstadoConsulta.Aguardando or EstadoConsulta.EmAtendimento)
            throw new RegraDeNegocioException("A chegada deste paciente já foi registrada.", conflito: true);
        if (c.Estado is not (EstadoConsulta.Agendada or EstadoConsulta.Confirmada))
            throw new RegraDeNegocioException($"Consulta {EstadosDaConsulta.Nome(c.Estado)} não recebe check-in.", conflito: true);
        if (DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(c.Inicio, fuso)) != DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso)))
            throw new RegraDeNegocioException("O check-in só vale no dia da consulta.", conflito: true);

        var de = c.Estado;
        c.Estado = EstadoConsulta.Aguardando;
        c.ChegouEm = agora;
        c.AtualizadoEm = agora;
        db.ConsultasEventos.Add(Evento(c.Id, de, EstadoConsulta.Aguardando, null));
        Trilha(AcoesTrilha.CheckIn, $"consulta:{c.Id}");
        await SalvarConcorrenteAsync(ct);
        await ServicoLembretes.DescartarPendentesAsync(db, c.Id, "O paciente já chegou.", agora, ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, c.ProfissionalId);
        await avisos.TvMudouAsync(contexto.ClinicaId);
        return (await DtosAsync([c], fuso, ct))[0];
    }

    /// <summary>Chegada marcada por engano (ou o paciente foi embora antes de ser chamado): volta ao
    /// estado de antes do check-in. Depois de chamado, não se desfaz.</summary>
    public async Task<ConsultaDto> DesfazerCheckInAsync(long id, CancellationToken ct)
    {
        var c = await db.Consultas.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        if (c.Estado != EstadoConsulta.Aguardando)
            throw new RegraDeNegocioException(c.Estado == EstadoConsulta.EmAtendimento
                ? "O paciente já foi chamado: a chegada não se desfaz."
                : "Este paciente não está na sala de espera.", conflito: true);
        var antes = await db.ConsultasEventos.AsNoTracking()
            .Where(e => e.ConsultaId == c.Id && e.Para == EstadoConsulta.Aguardando)
            .OrderByDescending(e => e.Quando).ThenByDescending(e => e.Id).Select(e => e.De).FirstOrDefaultAsync(ct);
        var para = antes == EstadoConsulta.Confirmada ? EstadoConsulta.Confirmada : EstadoConsulta.Agendada;
        var agora = Agora();
        c.Estado = para;
        c.ChegouEm = null;
        c.AtualizadoEm = agora;
        db.ConsultasEventos.Add(Evento(c.Id, EstadoConsulta.Aguardando, para, "chegada desfeita"));
        Trilha(AcoesTrilha.CheckInDesfeito, $"consulta:{c.Id}");
        await SalvarConcorrenteAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, c.ProfissionalId);
        await avisos.TvMudouAsync(contexto.ClinicaId);
        return (await DtosAsync([c], await leitor.FusoAsync(ct), ct))[0];
    }

    /// <summary>Chama da sala de espera. Quem agenda, ou o próprio profissional da consulta. Chamar com
    /// outro ainda em atendimento no mesmo profissional é permitido, a não ser que a clínica ligue a trava
    /// da chamada (`Clinica.TravaChamada`, desligada por padrão): aí é 409 até encerrar. "Encerrar e chamar" é a opção a mais que encerra esse e chama este numa transação.</summary>
    public Task<ConsultaDto> ChamarAsync(long id, CancellationToken ct) => ChamarComoAsync(id, encerrarAtual: false, ct);

    public Task<ConsultaDto> EncerrarEChamarAsync(long id, CancellationToken ct) => ChamarComoAsync(id, encerrarAtual: true, ct);

    private async Task<ConsultaDto> ChamarComoAsync(long id, bool encerrarAtual, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await db.Consultas.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        await ExigirAgendarOuProfissionalAsync(c, "Só quem agenda ou o profissional da consulta chama o paciente.", ct);
        await TravarAgendaAsync(c.ProfissionalId, ct);
        await db.Entry(c).ReloadAsync(ct);
        if (c.Estado != EstadoConsulta.Aguardando)
            throw new RegraDeNegocioException(c.Estado == EstadoConsulta.EmAtendimento
                ? "Este paciente já foi chamado."
                : "Só se chama quem está na sala de espera.", conflito: true);

        var agora = Agora();
        if (encerrarAtual)
        {
            // Só os de HOJE: atendimento esquecido de outro dia sai pela faixa da sala de espera, de
            // propósito, um por um.
            var fuso = await leitor.FusoAsync(ct);
            var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso));
            var iniUtc = HorarioDaClinica.ParaUtc(hoje.ToDateTime(TimeOnly.MinValue), fuso);
            var fimUtc = HorarioDaClinica.ParaUtc(hoje.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso);
            var atuais = await db.Consultas
                .Where(x => x.ProfissionalId == c.ProfissionalId && x.Estado == EstadoConsulta.EmAtendimento && x.Id != c.Id
                            && x.Inicio >= iniUtc && x.Inicio < fimUtc).ToListAsync(ct);
            foreach (var a in atuais) Finalizar(a, agora);
        }
        // Lida sob a trava da agenda do profissional: duas chamadas simultâneas não passam juntas.
        else if ((await leitor.ChamadasTravadasAsync(agora, await leitor.FusoAsync(ct), ct, c.ProfissionalId))
                 .TryGetValue(c.ProfissionalId, out var atual))
            throw new RegraDeNegocioException($"O profissional ainda está com {atual}. Encerre esse atendimento antes de chamar o próximo.", conflito: true);

        c.Estado = EstadoConsulta.EmAtendimento;
        c.ChamadoEm = agora;
        c.AtualizadoEm = agora;
        db.ConsultasEventos.Add(Evento(c.Id, EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento, null));
        Trilha(AcoesTrilha.PacienteChamado, $"consulta:{c.Id}");
        await SalvarConcorrenteAsync(ct);
        await tx.CommitAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, c.ProfissionalId);
        await avisos.TvMudouAsync(contexto.ClinicaId);
        return (await DtosAsync([c], await leitor.FusoAsync(ct), ct))[0];
    }

    private void Finalizar(Consulta c, DateTime agora)
    {
        var de = c.Estado;
        c.Estado = EstadoConsulta.Atendida;
        c.AtualizadoEm = agora;
        db.ConsultasEventos.Add(Evento(c.Id, de, EstadoConsulta.Atendida, null));
        Trilha(AcoesTrilha.AtendimentoFinalizado, $"consulta:{c.Id}");
    }

    /// <summary>Fim do atendimento: em atendimento (ou na sala, se a recepção encerra sem chamar) →
    /// atendida. Quem agenda, ou o próprio profissional.</summary>
    public async Task<ConsultaDto> FinalizarAsync(long id, CancellationToken ct)
    {
        var c = await db.Consultas.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        await ExigirAgendarOuProfissionalAsync(c, "Só quem agenda ou o profissional da consulta encerra o atendimento.", ct);
        if (c.Estado is not (EstadoConsulta.EmAtendimento or EstadoConsulta.Aguardando))
            throw new RegraDeNegocioException("Só se encerra o atendimento de quem chegou.", conflito: true);
        Finalizar(c, Agora());
        await SalvarConcorrenteAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, c.ProfissionalId);
        await avisos.TvMudouAsync(contexto.ClinicaId);
        return (await DtosAsync([c], await leitor.FusoAsync(ct), ct))[0];
    }

    /// <summary>Quem agenda passa; sem o gesto, só o profissional ligado ao login do usuário.</summary>
    private async Task ExigirAgendarOuProfissionalAsync(Consulta c, string recusa, CancellationToken ct)
    {
        if (contexto.Pode(Permissao.Agendar)) return;
        var dono = await db.Profissionais.AsNoTracking().Where(p => p.Id == c.ProfissionalId).Select(p => p.UsuarioId).FirstOrDefaultAsync(ct);
        if (dono is null || dono != contexto.UsuarioId) throw new RecursoNaoLiberadoException(recusa);
    }

    // ==================================================================== o coração: reservar
    /// <summary>Confere, e INSERE. Conflito sem encaixe = 409 com os motivos; passado = 400 sempre; e
    /// o banco tem a última palavra (23P01 = alguém ocupou entre a conferência e o INSERT).</summary>
    private async Task<Consulta> ReservarAsync(long profissionalId, long pacienteId, long? tipoConsultaId, string inicioTexto, bool forcar,
        long? excetoId, CancellationToken ct, Action<Consulta> preencher, bool doPortal = false, long? especialidadeId = null)
    {
        var (duracao, antecedenciaDaClinica, fuso) = await ServicoHorarios.ParametrosAsync(db, profissionalId, tipoConsultaId, ct);
        // A recepção marca sem antecedência mínima; o paciente, pelo portal, respeita a da clínica.
        var antecedencia = doPortal ? antecedenciaDaClinica : 0;
        var comeco = DataHora(inicioTexto);

        // Trava da agenda DESTE profissional até o fim da transação (advisory lock do Postgres). A
        // constraint cobre a consulta comum; o encaixe fica fora dela, então é esta trava que faz duas
        // marcações simultâneas no mesmo profissional se enfileirarem e a segunda ver a primeira.
        await TravarAgendaAsync(profissionalId, ct);
        var pedido = new IntervaloLocal(comeco, comeco.AddMinutes(duracao));
        var dia = DateOnly.FromDateTime(comeco);
        // Com especialidade escolhida, só os turnos dela (e os de "Todas") valem como grade.
        var d = (await leitor.DiasAsync(profissionalId, dia, dia, fuso, ct, especialidadeId))[0];
        var ocupados = await leitor.OcupadosAsync(profissionalId, dia, dia, fuso, excetoId, ct);
        var agoraLocal = HorarioDaClinica.ParaLocal(Agora(), fuso);
        var conflitos = MotorDeSlots.Conflitos(pedido, d.Turnos, d.Feriado is not null, d.Bloqueios, ocupados, agoraLocal, antecedencia);
        // O portal nunca força e nunca explica a agenda por dentro (bloqueio, motivo): só "acabou".
        if (doPortal && conflitos.Count > 0) throw HorarioDoPortalIndisponivel();

        if (conflitos.Any(c => c.Motivo == MotivoConflito.Passado))
            throw new RegraDeNegocioException("O horário já passou. Não se marca consulta no passado, nem por encaixe.");
        var encaixe = false;
        if (conflitos.Count > 0)
        {
            var dtos = conflitos.Select(c => new ConflitoDto(ServicoHorarios.Nome(c.Motivo), ServicoHorarios.Descricao(c.Motivo, d.Feriado),
                c.Com is { } i ? ServicoHorarios.Horario(i) : null)).ToList();
            if (!forcar)
                throw new ConflitoDeAgendaException("O horário tem conflito. " + string.Join(" ", dtos.Select(x => x.Descricao).Distinct()), dtos);
            contexto.Exigir(Permissao.ForcarEncaixe, "Só quem pode marcar encaixe usa um horário já ocupado.");
            // O mesmo paciente, no mesmo profissional, num horário que cruza: é o clique repetido, não
            // um encaixe. Visto sob a trava, então dois "forçar" simultâneos dão UM encaixe.
            var iniUtc = HorarioDaClinica.ParaUtc(pedido.Inicio, fuso);
            var fimUtc = HorarioDaClinica.ParaUtc(pedido.Fim, fuso);
            var ocupam = TextosConsulta.Ocupam;
            if (await db.Consultas.AnyAsync(c => c.ProfissionalId == profissionalId && c.PacienteId == pacienteId
                    && c.Inicio < fimUtc && c.Fim > iniUtc && ocupam.Contains(c.Estado) && c.Id != (excetoId ?? 0), ct))
                throw new ConflitoDeAgendaException("Este paciente já tem consulta com este profissional nesse horário.",
                    [new ConflitoDto("ocupado", "O mesmo paciente já está marcado nesse horário.", null)]);
            encaixe = true;
        }

        var agora = Agora();
        var nova = new Consulta
        {
            ProfissionalId = profissionalId, PacienteId = pacienteId, TipoConsultaId = tipoConsultaId,
            Inicio = HorarioDaClinica.ParaUtc(pedido.Inicio, fuso), Fim = HorarioDaClinica.ParaUtc(pedido.Fim, fuso),
            Estado = EstadoConsulta.Agendada, Encaixe = encaixe, CriadoEm = agora, AtualizadoEm = agora, CriadoPor = Quem
        };
        preencher(nova);
        db.Consultas.Add(nova);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            if (doPortal) throw HorarioDoPortalIndisponivel();
            throw new ConflitoDeAgendaException("O horário acabou de ser ocupado por outra marcação. Escolha outro.",
                [new ConflitoDto("ocupado", "Já há consulta nesse horário.", null)]);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
                                          && pg.ConstraintName == "uq_consultas_origem")
        {
            throw new RegraDeNegocioException("Esta consulta já foi remarcada.", conflito: true);
        }

        if (encaixe)
            Trilha(AcoesTrilha.EncaixeForcado,
                $"consulta:{nova.Id}:" + string.Join(",", conflitos.Select(c => ServicoHorarios.Nome(c.Motivo)).Distinct()));
        return nova;
    }

    // ==================================================================== portal público
    /// <summary>A marcação do PORTAL (Fase 3): a mesma reserva da recepção — mesma trava por
    /// profissional, mesma constraint — sem encaixe e com a antecedência da clínica. O paciente é
    /// achado pelo par telefone + nome (o mesmo critério da recepção) ou nasce com o mínimo.
    /// Quem chama já assumiu a clínica do slug (`ContextoDeFundo`).</summary>
    internal async Task<Consulta> MarcarPeloPortalAsync(long profissionalId, string inicio, string nome, string telefoneChave,
        bool exigeAprovacao, int maxEmAbertoPorTelefone, CancellationToken ct)
    {
        CanalDoEvento = CanalEvento.Portal;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var agora = Agora();
        // Anti-abuso: um WhatsApp não segura a agenda inteira. Conta o que ele tem em aberto pelo portal.
        var emAberto = await db.Consultas.AsNoTracking().CountAsync(c => c.Canal == CanalConsulta.Portal && c.Inicio > agora
            && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada || c.Estado == EstadoConsulta.Solicitada)
            && db.Pacientes.Any(p => p.Id == c.PacienteId && p.Telefone == telefoneChave), ct);
        if (emAberto >= maxEmAbertoPorTelefone)
            throw new RegraDeNegocioException(
                "Este WhatsApp já tem marcações em aberto pela agenda online. Para marcar outra, fale com a clínica.", conflito: true);

        var paciente = await PacienteDoPortalAsync(nome, telefoneChave, ct);
        var estado = exigeAprovacao ? EstadoConsulta.Solicitada : EstadoConsulta.Agendada;
        var nova = await ReservarAsync(profissionalId, paciente.Id, null, inicio, false, null, ct, c =>
        {
            c.Canal = CanalConsulta.Portal;
            c.Estado = estado;
        }, doPortal: true);
        db.ConsultasEventos.Add(Evento(nova.Id, null, estado, "pela agenda online"));
        // O pedido que espera aprovação ganha os lembretes quando for aprovado.
        if (estado == EstadoConsulta.Agendada) await ServicoLembretes.PlanejarAsync(db, nova, await leitor.FusoAsync(ct), agora, ct);
        Trilha(AcoesTrilha.ConsultaMarcadaPeloPortal, $"consulta:{nova.Id}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, nova.ProfissionalId);
        return nova;
    }

    /// <summary>Mesmo telefone + mesmo nome = o paciente que já existe (inclusive desativado: é a
    /// mesma pessoa). Senão, cadastro mínimo. Duas marcações simultâneas do mesmo paciente novo: a
    /// segunda bate no índice único e reaproveita o da primeira.</summary>
    private async Task<Paciente> PacienteDoPortalAsync(string nome, string telefoneChave, CancellationToken ct)
    {
        var chaveNome = nome.ToLower();
        async Task<Paciente?> Achar() => await db.Pacientes.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Telefone == telefoneChave && EF.Property<string>(x, "NomeChave") == chaveNome, ct);
        if (await Achar() is { } existente)
        {
            // Importado sem autorização: ao marcar por aqui, a pessoa é avisada de que os lembretes chegam no WhatsApp.
            if (existente.AutorizacaoLembrete != AutorizacaoLembrete.Autorizado)
            {
                var p0 = await db.Pacientes.FirstAsync(x => x.Id == existente.Id, ct);
                await ServicoLembretes.AutorizarAsync(db, contexto.ClinicaId, null, p0, "Marcou pela agenda online", Agora(), ct);
                await db.SaveChangesAsync(ct);
            }
            return existente;
        }

        var p = new Paciente { Nome = nome, Telefone = telefoneChave, CriadoEm = Agora(), AtualizadoEm = Agora() };
        db.Pacientes.Add(p);
        await db.Database.ExecuteSqlRawAsync("SAVEPOINT paciente_portal", ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await db.Database.ExecuteSqlRawAsync("ROLLBACK TO SAVEPOINT paciente_portal", ct);
            db.Entry(p).State = EntityState.Detached;
            var achado = await Achar();
            if (achado is null) throw;
            return achado;
        }
        Trilha(AcoesTrilha.PacienteCriado, $"paciente:{p.Id}");
        return p;
    }

    private static RegraDeNegocioException HorarioDoPortalIndisponivel() =>
        new("Esse horário não está mais disponível. Escolha outro.", conflito: true);

    // ==================================================================== paciente
    private async Task<Paciente> PacienteAsync(long? pacienteId, NovoPacienteMinimo? novo, CancellationToken ct)
    {
        if (pacienteId is { } id)
        {
            if (novo is not null) throw new RegraDeNegocioException("Informe o paciente OU os dados de um paciente novo, não os dois.");
            return await db.Pacientes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct)
                   ?? throw new NaoEncontradoException("Paciente não encontrado.");
        }
        if (novo is null) throw new RegraDeNegocioException("Informe o paciente.");
        contexto.Exigir(Permissao.GerenciarPacientes, "Só quem cadastra pacientes cria paciente novo na marcação.");

        var nome = ServicoPacientes.NomeDoPaciente(novo.Nome);
        var telefone = ServicoPacientes.Telefone(novo.Telefone);
        // Mesmo nome e mesmo telefone já cadastrados: é ele, não um segundo paciente.
        if (telefone is not null)
        {
            var chaveNome = nome.ToLower();
            var existente = await db.Pacientes.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Telefone == telefone && EF.Property<string>(x, "NomeChave") == chaveNome, ct);
            if (existente is not null) return existente;
        }
        var p = new Paciente { Nome = nome, Telefone = telefone, CriadoEm = Agora(), AtualizadoEm = Agora() };
        db.Pacientes.Add(p);
        await db.SaveChangesAsync(ct);
        Trilha(AcoesTrilha.PacienteCriado, $"paciente:{p.Id}");
        return p;
    }

    // ==================================================================== apoio
    /// <summary>Trava da agenda do profissional até o fim da transação (advisory lock do Postgres).</summary>
    private Task TravarAgendaAsync(long profissionalId, CancellationToken ct) => TravarAgendaAsync(db, profissionalId, ct);
    internal static Task TravarAgendaAsync(CareInDbContext db, long profissionalId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"carein:agenda:" + profissionalId}, 0))", ct);

    private async Task SalvarConcorrenteAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new RegraDeNegocioException("A consulta mudou enquanto você editava. Recarregue e tente de novo.", conflito: true);
        }
    }

    private async Task<IReadOnlyList<ConsultaDto>> DtosAsync(IReadOnlyList<Consulta> consultas, string fuso, CancellationToken ct)
    {
        if (consultas.Count == 0) return [];
        var ids = consultas.Select(c => c.Id).ToList();
        var profIds = consultas.Select(c => c.ProfissionalId).Distinct().ToList();
        var pacIds = consultas.Select(c => c.PacienteId).Distinct().ToList();
        var tipoIds = consultas.Where(c => c.TipoConsultaId != null).Select(c => c.TipoConsultaId!.Value).Distinct().ToList();

        var profs = await db.Profissionais.AsNoTracking().Where(p => profIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new { p.Nome, p.Cor }, ct);
        var pacs = await db.Pacientes.AsNoTracking().Where(p => pacIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new { p.Nome, p.Telefone, p.Teste }, ct);
        var tipos = await db.TiposConsulta.AsNoTracking().Where(t => tipoIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Nome, ct);
        var remarcadas = await db.Consultas.AsNoTracking().Where(c => c.OrigemId != null && ids.Contains(c.OrigemId.Value))
            .ToDictionaryAsync(c => c.OrigemId!.Value, c => c.Id, ct);
        var origemIds = consultas.Where(c => c.OrigemId != null).Select(c => c.OrigemId!.Value).Distinct().ToList();
        var origens = origemIds.Count == 0 ? [] : await db.Consultas.AsNoTracking().Where(c => origemIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Inicio, ct);

        return consultas.Select(c => new ConsultaDto(c.Id, c.ProfissionalId, profs[c.ProfissionalId].Nome, profs[c.ProfissionalId].Cor,
            c.PacienteId, pacs[c.PacienteId].Nome, pacs[c.PacienteId].Telefone is { } t ? CanonicalizadorTelefone.Formatar(t) : null,
            c.TipoConsultaId, c.TipoConsultaId is { } tid ? tipos[tid] : null,
            HoraLocal(c.Inicio, fuso), HoraLocal(c.Fim, fuso), EstadosDaConsulta.Nome(c.Estado), c.Encaixe, c.Observacao,
            c.OrigemId, remarcadas.TryGetValue(c.Id, out var para) ? para : null, c.RetornoDeId,
            c.RetornoAte?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), TextosConsulta.Canal.Texto(c.Canal),
            c.OrigemId is { } o && origens.TryGetValue(o, out var antes) ? HoraLocal(antes, fuso) : null,
            pacs[c.PacienteId].Teste)).ToList();
    }

    private ConsultaEvento Evento(long consultaId, EstadoConsulta? de, EstadoConsulta para, string? motivo) => new()
    {
        ConsultaId = consultaId, De = de, Para = para, Motivo = motivo, UsuarioId = Quem, Canal = CanalDoEvento, Quando = Agora()
    };

    /// <summary>Por onde vem o gesto desta requisição: a recepção, salvo quando o portal ou a
    /// resposta no WhatsApp chamam (o escopo é de um gesto só).</summary>
    internal CanalEvento CanalDoEvento { get; set; } = CanalEvento.Recepcao;

    /// <summary>Quem fez: o usuário logado, ou ninguém (o paciente, pelo portal).</summary>
    private long? Quem => contexto.UsuarioId == 0 ? null : contexto.UsuarioId;

    private void Trilha(string acao, string alvo) =>
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, Quem, acao,
            CanalDoEvento == CanalEvento.Recepcao ? alvo : $"{alvo}:{TextosConsulta.CanalEvento.Texto(CanalDoEvento)}");

    private DateTime Agora() => relogio.GetUtcNow().UtcDateTime;

    private static string HoraLocal(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    private static DateTime DataHora(string? texto) =>
        DateTime.TryParseExact(texto?.Trim(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new RegraDeNegocioException("Início inválido. Use AAAA-MM-DDTHH:mm.");

    private static DateOnly Data(string? texto) =>
        DateOnly.TryParseExact(texto?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new RegraDeNegocioException("Data inválida. Use AAAA-MM-DD.");

    private static string? Opcional(string? texto, int max, string campo)
    {
        var limpo = texto?.Trim();
        if (string.IsNullOrEmpty(limpo)) return null;
        if (limpo.Length > max) throw new RegraDeNegocioException($"{campo} passa de {max} caracteres.");
        return limpo;
    }
}
