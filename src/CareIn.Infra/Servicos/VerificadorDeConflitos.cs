using System.Globalization;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== QUEM FICOU FORA DO HORÁRIO =====================
///
/// Depois de uma mudança de grade, exceção, bloqueio ou feriado: as consultas FUTURAS, agendadas ou
/// confirmadas, que não cabem mais no que sobrou do dia. Regra do Muse: NADA se cancela sozinho — a
/// mudança vale, e a lista volta para a recepção remarcar. Encaixe forçado não entra (já foi marcado
/// fora do horário de propósito). Sem `ate`, vale todo o futuro marcado.
/// ======================================================================</summary>
public sealed class VerificadorDeConflitos(CareInDbContext db, LeitorDeAgenda leitor, TimeProvider relogio)
{
    public async Task<IReadOnlyList<ConsultaAfetada>> AfetadasAsync(long? profissionalId, DateOnly de, DateOnly? ate, CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var agoraUtc = relogio.GetUtcNow().UtcDateTime;
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agoraUtc, fuso));
        if (de < hoje) de = hoje;
        if (ate is { } a && a < de) return [];

        var inicioUtc = HorarioDaClinica.ParaUtc(de.ToDateTime(TimeOnly.MinValue), fuso);
        DateTime? fimUtc = ate is { } ultimo ? HorarioDaClinica.ParaUtc(ultimo.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso) : null;
        var consultas = await db.Consultas.AsNoTracking()
            .Where(c => (profissionalId == null || c.ProfissionalId == profissionalId)
                        && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada
                            || c.Estado == EstadoConsulta.Aguardando || c.Estado == EstadoConsulta.EmAtendimento)
                        && !c.Encaixe && c.Inicio >= agoraUtc && c.Inicio >= inicioUtc && (fimUtc == null || c.Inicio < fimUtc))
            .Join(db.Profissionais, c => c.ProfissionalId, p => p.Id, (c, p) => new { c, Profissional = p.Nome })
            .Join(db.Pacientes, x => x.c.PacienteId, p => p.Id, (x, p) => new { x.c, x.Profissional, Paciente = p.Nome })
            .OrderBy(x => x.c.Inicio).ToListAsync(ct);
        if (consultas.Count == 0) return [];

        var afetadas = new List<ConsultaAfetada>();
        foreach (var grupo in consultas.GroupBy(x => x.c.ProfissionalId))
        {
            // Só os dias que têm consulta: sem horizonte artificial, e sem carregar anos vazios.
            var datas = grupo.Select(x => DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(x.c.Inicio, fuso))).ToList();
            var dias = (await leitor.DiasAsync(grupo.Key, datas.Min(), datas.Max(), fuso, ct)).ToDictionary(d => d.Data);
            foreach (var x in grupo)
            {
                var ini = HorarioDaClinica.ParaLocal(x.c.Inicio, fuso);
                var pedido = new IntervaloLocal(ini, HorarioDaClinica.ParaLocal(x.c.Fim, fuso));
                var dia = dias[DateOnly.FromDateTime(ini)];
                string? motivo = dia.Feriado is not null ? $"Feriado: {dia.Feriado}."
                    : dia.Bloqueios.Any(b => b.Cruza(pedido)) ? "Cai num bloqueio."
                    : !dia.Turnos.Any(t => t.Inicio <= pedido.Inicio && pedido.Fim <= t.Fim) ? "Fora do horário de atendimento."
                    : null;
                if (motivo is not null)
                    afetadas.Add(new ConsultaAfetada(x.c.Id, x.Profissional, x.Paciente,
                        ini.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), motivo));
            }
        }
        return afetadas.OrderBy(a => a.Inicio, StringComparer.Ordinal).ToList();
    }
}
