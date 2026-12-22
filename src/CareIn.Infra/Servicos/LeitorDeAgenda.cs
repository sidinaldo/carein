using CareIn.Core.Entidades;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>Um dia do profissional, já carregado e em hora local: o que as funções puras precisam.</summary>
public sealed record DiaCarregado(DateOnly Data, IReadOnlyList<IntervaloLocal> Turnos, bool Excecao, string? Feriado,
    IReadOnlyList<IntervaloLocal> Bloqueios)
{
    public IReadOnlyList<IntervaloLocal> Livre =>
        Feriado is null ? Disponibilidade.Livre(Turnos, Bloqueios) : [];
}

/// <summary>Carrega do banco, de uma vez para um intervalo de dias, grade, exceções, feriados e
/// bloqueios (expandidos na recorrência) de um profissional. Só leitura, pela clínica do contexto.
/// Quem decide o que fazer com o dia são as funções puras (`Disponibilidade`, `MotorDeSlots`).</summary>
public sealed class LeitorDeAgenda(CareInDbContext db)
{
    public async Task<string> FusoAsync(CancellationToken ct) =>
        await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstOrDefaultAsync(ct)
        ?? throw new Core.Servicos.NaoEncontradoException();

    /// <summary>A trava da chamada: com ela ligada na clínica, os profissionais que ainda têm paciente em
    /// atendimento HOJE e o nome curto de quem está lá. Vazio = ninguém travado (ou trava desligada). O
    /// esquecido de outro dia não trava: sai pela faixa da sala de espera.</summary>
    public async Task<IReadOnlyDictionary<long, string>> ChamadasTravadasAsync(DateTime agoraUtc, string fuso, CancellationToken ct,
        long? profissionalId = null)
    {
        if (!await db.Clinicas.AsNoTracking().Select(c => c.TravaChamada).FirstOrDefaultAsync(ct)) return new Dictionary<long, string>();
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agoraUtc, fuso));
        var iniUtc = HorarioDaClinica.ParaUtc(hoje.ToDateTime(TimeOnly.MinValue), fuso);
        var fimUtc = HorarioDaClinica.ParaUtc(hoje.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso);
        var atuais = await (
                from c in db.Consultas
                join p in db.Pacientes on c.PacienteId equals p.Id
                where c.Estado == EstadoConsulta.EmAtendimento && c.Inicio >= iniUtc && c.Inicio < fimUtc
                      && (profissionalId == null || c.ProfissionalId == profissionalId)
                orderby c.ChamadoEm
                select new { c.ProfissionalId, p.Nome })
            .AsNoTracking().ToListAsync(ct);
        return atuais.GroupBy(x => x.ProfissionalId)
            .ToDictionary(g => g.Key, g => ServicoSalaDeEspera.Juntar(g.Select(x => ServicoTv.NomeCurto(x.Nome)).ToList()));
    }

    /// <summary>As consultas que ocupam a agenda do profissional no período (encaixes inclusive), em
    /// hora local. `excetoId`: a consulta que está sendo remarcada não ocupa o lugar dela mesma.</summary>
    public async Task<IReadOnlyList<IntervaloLocal>> OcupadosAsync(long profissionalId, DateOnly de, DateOnly ate, string fuso,
        long? excetoId, CancellationToken ct)
    {
        var inicioUtc = HorarioDaClinica.ParaUtc(de.ToDateTime(TimeOnly.MinValue), fuso);
        var fimUtc = HorarioDaClinica.ParaUtc(ate.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso);
        var ocupam = TextosConsulta.Ocupam;
        var lista = await db.Consultas.AsNoTracking()
            .Where(c => c.ProfissionalId == profissionalId && c.Inicio < fimUtc && c.Fim > inicioUtc
                        && ocupam.Contains(c.Estado) && c.Id != (excetoId ?? 0))
            .Select(c => new { c.Inicio, c.Fim }).ToListAsync(ct);
        return lista.Select(c => new IntervaloLocal(HorarioDaClinica.ParaLocal(c.Inicio, fuso), HorarioDaClinica.ParaLocal(c.Fim, fuso)))
            .ToList();
    }

    /// <summary>A grade semanal do profissional, com especialidade e sala de cada turno.</summary>
    public async Task<IReadOnlyList<TurnoDaGrade>> GradeAsync(long profissionalId, CancellationToken ct) =>
        (await db.GradeTurnos.AsNoTracking().Where(g => g.ProfissionalId == profissionalId)
            .Select(g => new { g.DiaSemana, g.Inicio, g.Fim, g.EspecialidadeId, g.Sala }).ToListAsync(ct))
            .Select(g => new TurnoDaGrade(g.DiaSemana, g.Inicio, g.Fim, g.EspecialidadeId, g.Sala)).ToList();

    /// <summary>`especialidadeId`: só os turnos dessa especialidade e os sem especialidade. Nulo = todos.
    /// Dia de exceção não olha especialidade (os turnos dela valem para todas).</summary>
    public async Task<IReadOnlyList<DiaCarregado>> DiasAsync(long profissionalId, DateOnly de, DateOnly ate, string fuso, CancellationToken ct,
        long? especialidadeId = null)
    {
        var grade = GradeDaEspecialidade.Filtrar(await GradeAsync(profissionalId, ct), especialidadeId)
            .Select(g => (g.DiaSemana, g.Inicio, g.Fim)).ToList();
        var excecoes = await db.ExcecoesGrade.AsNoTracking().Include(e => e.Turnos)
            .Where(e => e.ProfissionalId == profissionalId && e.Data >= de && e.Data <= ate)
            .ToDictionaryAsync(e => e.Data, ct);
        var feriados = await db.Feriados.AsNoTracking().Where(f => f.Data >= de && f.Data <= ate)
            .ToDictionaryAsync(f => f.Data, f => f.Nome, ct);

        var deLocal = de.ToDateTime(TimeOnly.MinValue);
        var ateLocal = ate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var inicioUtc = HorarioDaClinica.ParaUtc(deLocal, fuso);
        var fimUtc = HorarioDaClinica.ParaUtc(ateLocal, fuso);
        var candidatos = await db.Bloqueios.AsNoTracking()
            .Where(b => b.ProfissionalId == profissionalId || b.ProfissionalId == null)
            .Where(b => b.Inicio < fimUtc && (b.Fim > inicioUtc || b.Recorrencia != RecorrenciaBloqueio.Nenhuma))
            .ToListAsync(ct);
        var bloqueios = candidatos.SelectMany(b =>
            Bloqueios.Ocorrencias(b.Inicio, b.Fim, b.Recorrencia, b.RecorrenteAte, fuso, deLocal, ateLocal)).ToList();

        var dias = new List<DiaCarregado>();
        for (var d = de; d <= ate; d = d.AddDays(1))
        {
            excecoes.TryGetValue(d, out var excecao);
            var turnos = Disponibilidade.TurnosDoDia(d, grade, excecao?.Turnos.Select(t => (t.Inicio, t.Fim)).ToList());
            var inicioDia = d.ToDateTime(TimeOnly.MinValue);
            var doDia = new IntervaloLocal(inicioDia, inicioDia.AddDays(1));
            dias.Add(new DiaCarregado(d, turnos, excecao is not null, feriados.GetValueOrDefault(d),
                bloqueios.Where(b => b.Cruza(doDia)).ToList()));
        }
        return dias;
    }

    /// <summary>A sala de cada consulta (por id), para a TV e a sala de espera: a do turno da grade onde
    /// ela começa, ou a do profissional. Nula = sem sala, a tela mostra só o profissional.</summary>
    public async Task<IReadOnlyDictionary<long, string?>> SalasAsync(
        IReadOnlyCollection<(long ConsultaId, long ProfissionalId, DateTime InicioLocal)> consultas, CancellationToken ct)
    {
        if (consultas.Count == 0) return new Dictionary<long, string?>();
        var profs = consultas.Select(c => c.ProfissionalId).Distinct().ToList();
        var salas = await db.Profissionais.AsNoTracking().Where(p => profs.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Sala, ct);
        var grade = (await db.GradeTurnos.AsNoTracking().Where(g => profs.Contains(g.ProfissionalId))
                .Select(g => new { g.ProfissionalId, g.DiaSemana, g.Inicio, g.Fim, g.Sala }).ToListAsync(ct))
            .GroupBy(g => g.ProfissionalId)
            .ToDictionary(g => g.Key, g => g.Select(t => new TurnoDaGrade(t.DiaSemana, t.Inicio, t.Fim, null, t.Sala)).ToList());
        var dias = consultas.Select(c => DateOnly.FromDateTime(c.InicioLocal)).Distinct().ToList();
        var excecoes = (await db.ExcecoesGrade.AsNoTracking().Where(e => profs.Contains(e.ProfissionalId) && dias.Contains(e.Data))
            .Select(e => new { e.ProfissionalId, e.Data }).ToListAsync(ct)).Select(e => (e.ProfissionalId, e.Data)).ToHashSet();
        return consultas.ToDictionary(c => c.ConsultaId, c => GradeDaEspecialidade.Sala(c.InicioLocal,
            grade.GetValueOrDefault(c.ProfissionalId) ?? [], excecoes.Contains((c.ProfissionalId, DateOnly.FromDateTime(c.InicioLocal))),
            salas.GetValueOrDefault(c.ProfissionalId)));
    }
}
