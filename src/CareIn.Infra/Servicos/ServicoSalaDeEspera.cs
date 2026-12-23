using System.Globalization;
using CareIn.Core;
using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== A SALA DE ESPERA =====================
///
/// As consultas de HOJE (no fuso da clínica) em três filas:
///   • a chegar: agendada ou confirmada, com o atraso já contado quando o horário passou;
///   • na sala: `aguardando` (fez check-in), na ordem do horário marcado, com o tempo de espera;
///   • em atendimento: chamados, na ordem da chamada.
/// Atendidas e faltas entram só como contagem; pedido do portal, cancelada e remarcada não aparecem.
/// Os botões vêm decididos daqui: check-in é de quem agenda; chamar e encerrar, de quem agenda ou do
/// próprio profissional da consulta (o médico chama da tela dele).
/// ======================================================================</summary>
public sealed class ServicoSalaDeEspera(CareInDbContext db, IContextoClinica contexto, LeitorDeAgenda leitor, TimeProvider relogio)
    : IServicoSalaDeEspera
{
    private static readonly EstadoConsulta[] DoDia =
    [
        EstadoConsulta.Agendada, EstadoConsulta.Confirmada, EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento,
        EstadoConsulta.Atendida, EstadoConsulta.Faltou
    ];

    public const int MaxEsquecidos = 20;

    public async Task<SalaDeEsperaDto> ObterAsync(long? profissionalId, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var agora = relogio.GetUtcNow().UtcDateTime;
        var agoraLocal = HorarioDaClinica.ParaLocal(agora, fuso);
        var hoje = DateOnly.FromDateTime(agoraLocal);
        var iniUtc = HorarioDaClinica.ParaUtc(hoje.ToDateTime(TimeOnly.MinValue), fuso);
        var fimUtc = HorarioDaClinica.ParaUtc(hoje.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso);

        var linhas = await (
                from c in db.Consultas
                join p in db.Pacientes on c.PacienteId equals p.Id
                join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                where c.Inicio >= iniUtc && c.Inicio < fimUtc && DoDia.Contains(c.Estado)
                      && (profissionalId == null || c.ProfissionalId == profissionalId)
                orderby c.Inicio, prof.Nome, c.Id
                select new Linha(c, p.Nome, prof.Nome, prof.Cor, prof.UsuarioId, p.Telefone))
            .AsNoTracking().ToListAsync(ct);

        // A conversa é da recepção (decisão da Fase 1): quem não atende conversas não recebe nem o id.
        var conversas = new Dictionary<string, long>();
        if (contexto.Pode(Permissao.AtenderConversas))
        {
            var telefones = linhas.Where(x => x.Telefone != null).Select(x => x.Telefone!).Distinct().ToList();
            if (telefones.Count > 0)
                conversas = (await db.Conversas.AsNoTracking().Where(c => telefones.Contains(c.TelefoneChave))
                        .Select(c => new { c.TelefoneChave, c.Id, c.UltimaMensagemEm }).ToListAsync(ct))
                    .GroupBy(c => c.TelefoneChave)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.UltimaMensagemEm).First().Id);
        }
        var verFicha = contexto.Pode(Permissao.VerPacientes);

        // Quem cada profissional tem em atendimento HOJE. Com alguém lá, a sala oferece também "Encerrar e
        // chamar", com o nome curto de quem sai. Os de outros dias ficam na faixa de esquecidos.
        var emAtendimento = linhas.Where(x => x.C.Estado == EstadoConsulta.EmAtendimento)
            .OrderBy(x => x.C.ChamadoEm)
            .GroupBy(x => x.C.ProfissionalId)
            .ToDictionary(g => g.Key, g => Juntar(g.Select(x => ServicoTv.NomeCurto(x.Paciente)).ToList()));

        var travadas = await leitor.ChamadasTravadasAsync(agora, fuso, ct, profissionalId);

        var salas = await leitor.SalasAsync(linhas.Select(x => (x.C.Id, x.C.ProfissionalId, HorarioDaClinica.ParaLocal(x.C.Inicio, fuso))).ToList(), ct);
        var agenda = contexto.Pode(Permissao.Agendar);
        ItemSalaDeEspera Item(Linha x)
        {
            var c = x.C;
            var proprio = agenda || (x.UsuarioId is { } u && u == contexto.UsuarioId);
            var aChegar = c.Estado is EstadoConsulta.Agendada or EstadoConsulta.Confirmada;
            int? atraso = aChegar && c.Inicio < agora ? (int)Math.Floor((agora - c.Inicio).TotalMinutes) : null;
            int? espera = c.Estado == EstadoConsulta.Aguardando && c.ChegouEm is { } ch ? (int)Math.Floor((agora - ch).TotalMinutes) : null;
            // Chegou cedo não é espera: conta o que falta para o horário. Passado o horário, a espera
            // conta dele (ou da chegada, se chegou depois).
            int? faltam = null, alem = null, chegouAtrasado = null;
            if (c.Estado == EstadoConsulta.Aguardando)
            {
                if (c.Inicio > agora) faltam = (int)Math.Ceiling((c.Inicio - agora).TotalMinutes);
                else
                {
                    var desde = c.ChegouEm is { } ch2 && ch2 > c.Inicio ? ch2 : c.Inicio;
                    if (desde > c.Inicio) chegouAtrasado = (int)Math.Floor((desde - c.Inicio).TotalMinutes);
                    alem = (int)Math.Floor((agora - desde).TotalMinutes);
                }
            }
            int? atendendo = c.Estado == EstadoConsulta.EmAtendimento && c.ChamadoEm is { } cm ? Math.Max(0, (int)Math.Floor((agora - cm).TotalMinutes)) : null;
            return new ItemSalaDeEspera(c.Id, Hora(c.Inicio, fuso), Hora(c.Fim, fuso), c.ProfissionalId, x.Profissional,
                x.Cor, c.PacienteId, x.Paciente, EstadosDaConsulta.Nome(c.Estado),
                c.ChegouEm is { } a ? Hora(a, fuso) : null, c.ChamadoEm is { } b ? Hora(b, fuso) : null, atraso, espera,
                PodeCheckIn: agenda && aChegar,
                PodeDesfazerCheckIn: agenda && c.Estado == EstadoConsulta.Aguardando,
                PodeChamar: proprio && c.Estado == EstadoConsulta.Aguardando && !travadas.ContainsKey(c.ProfissionalId),
                PodeFinalizar: proprio && c.Estado is EstadoConsulta.Aguardando or EstadoConsulta.EmAtendimento,
                Sala: salas.GetValueOrDefault(c.Id),
                EncerraAntes: proprio && c.Estado == EstadoConsulta.Aguardando ? emAtendimento.GetValueOrDefault(c.ProfissionalId) : null,
                FaltamMinutos: faltam, AlemDoHorarioMinutos: alem, EmAtendimentoMinutos: atendendo,
                PodeMarcarFalta: agenda && aChegar && c.Inicio <= agora,
                PodeVerFicha: verFicha,
                ConversaId: x.Telefone is { } t && conversas.TryGetValue(t, out var conv) ? conv : null,
                ChegouAtrasadoMinutos: chegouAtrasado,
                ChamadaTravada: proprio && c.Estado == EstadoConsulta.Aguardando && travadas.ContainsKey(c.ProfissionalId));
        }

        var itens = linhas.Select(x => (c: x.C, Item: Item(x))).ToList();

        // Esquecidos: chegou ou foi chamado em dia anterior e ninguém encerrou. Só mostra; não encerra.
        // A lista tem teto; o total é contado à parte, para o número da faixa cair a cada encerrado.
        var abertosAntes = db.Consultas.Where(c => c.Inicio < iniUtc
            && (c.Estado == EstadoConsulta.EmAtendimento || c.Estado == EstadoConsulta.Aguardando)
            && (profissionalId == null || c.ProfissionalId == profissionalId));
        var esquecidos = (await (
                from c in abertosAntes
                join p in db.Pacientes on c.PacienteId equals p.Id
                join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                orderby c.Inicio descending
                select new Linha(c, p.Nome, prof.Nome, prof.Cor, prof.UsuarioId, null))
            .AsNoTracking().Take(MaxEsquecidos).ToListAsync(ct))
            .Select(x => new ItemSalaDeEsperaEsquecido(x.C.Id,
                HorarioDaClinica.ParaLocal(x.C.Inicio, fuso).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Hora(x.C.Inicio, fuso),
                x.Profissional, x.Paciente, EstadosDaConsulta.Nome(x.C.Estado),
                agenda || (x.UsuarioId is { } u && u == contexto.UsuarioId)))
            .ToList();
        var totalEsquecidos = esquecidos.Count < MaxEsquecidos ? esquecidos.Count : await abertosAntes.CountAsync(ct);
        return new SalaDeEsperaDto(hoje.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), agoraLocal.ToString("HH:mm", CultureInfo.InvariantCulture),
            itens.Where(i => i.c.Estado is EstadoConsulta.Agendada or EstadoConsulta.Confirmada).Select(i => i.Item).ToList(),
            itens.Where(i => i.c.Estado == EstadoConsulta.Aguardando).Select(i => i.Item).ToList(),
            itens.Where(i => i.c.Estado == EstadoConsulta.EmAtendimento).OrderBy(i => i.c.ChamadoEm).Select(i => i.Item).ToList(),
            itens.Count(i => i.c.Estado == EstadoConsulta.Atendida), itens.Count(i => i.c.Estado == EstadoConsulta.Faltou), esquecidos, totalEsquecidos);
    }

    /// <summary>"Ana", "Ana e Bia", "Ana, Bia e Caio".</summary>
    public static string Juntar(IReadOnlyList<string> nomes) =>
        nomes.Count <= 1 ? string.Concat(nomes) : $"{string.Join(", ", nomes.Take(nomes.Count - 1))} e {nomes[^1]}";

    private sealed record Linha(Consulta C, string Paciente, string Profissional, string Cor, long? UsuarioId, string? Telefone);

    private static string Hora(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("HH:mm", CultureInfo.InvariantCulture);
}
