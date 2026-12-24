using System.Globalization;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== GRADE, EXCEÇÕES, BLOQUEIOS E FERIADOS =====================
///
/// Tudo pela clínica do token (filtro global): profissional de outra clínica = 404. A hora entra e
/// sai em hora LOCAL da clínica; bloqueio vira instante UTC aqui, com o fuso dela. A conta de "o que
/// sobra no dia" é das funções puras de `Core.Tempo` — este serviço só carrega e entrega.
/// ======================================================================</summary>
public sealed class ServicoGrade(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, LeitorDeAgenda leitor,
    VerificadorDeConflitos verificador, IAvisosAoVivo avisos) : IServicoGrade
{
    private const int MaxTurnosPorDia = 6;

    // ==================================================================== grade semanal
    public async Task<GradeDto> GradeAsync(long profissionalId, CancellationToken ct)
    {
        await ProfissionalAsync(profissionalId, ct);
        var turnos = await db.GradeTurnos.AsNoTracking().Where(g => g.ProfissionalId == profissionalId)
            .OrderBy(g => g.DiaSemana).ThenBy(g => g.Inicio).ToListAsync(ct);
        return new GradeDto(profissionalId, turnos.Select(t => new TurnoSemanal(t.DiaSemana, Hora(t.Inicio), Hora(t.Fim), t.EspecialidadeId, t.Sala)).ToList());
    }

    /// <summary>Troca a semana INTEIRA (é assim que a tela edita): o que não veio, sai.</summary>
    public Task<GradeDto> AlterarGradeAsync(long profissionalId, AlteracaoGrade a, CancellationToken ct) =>
        GravarGradeAsync(profissionalId, a, simular: false, ct);

    /// <summary>Mesma validação e mesma conta de consultas afetadas, sem gravar (a transação volta):
    /// a tela mostra o conflito enquanto edita, antes de salvar.</summary>
    public Task<GradeDto> SimularGradeAsync(long profissionalId, AlteracaoGrade a, CancellationToken ct) =>
        GravarGradeAsync(profissionalId, a, simular: true, ct);

    private async Task<GradeDto> GravarGradeAsync(long profissionalId, AlteracaoGrade a, bool simular, CancellationToken ct)
    {
        var novos = await TurnosNovosAsync(profissionalId, a, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.GradeTurnos.Where(g => g.ProfissionalId == profissionalId).ExecuteDeleteAsync(ct);
        db.GradeTurnos.AddRange(novos);
        if (simular)
        {
            await db.SaveChangesAsync(ct);
            var simulada = await GradeAsync(profissionalId, ct) with
            {
                ConsultasAfetadas = await verificador.AfetadasAsync(profissionalId, await HojeAsync(ct), null, ct)
            };
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return simulada;
        }
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.GradeAlterada,
            $"profissional:{profissionalId}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, profissionalId);
        return await GradeAsync(profissionalId, ct) with
        {
            ConsultasAfetadas = await verificador.AfetadasAsync(profissionalId, await HojeAsync(ct), null, ct)
        };
    }

    /// <summary>A semana pedida, conferida: horários válidos e especialidades que são deste profissional.</summary>
    private async Task<List<GradeTurno>> TurnosNovosAsync(long profissionalId, AlteracaoGrade a, CancellationToken ct)
    {
        await ProfissionalAsync(profissionalId, ct);
        var dele = (await db.ProfissionaisEspecialidades.AsNoTracking().Where(v => v.ProfissionalId == profissionalId)
            .Select(v => v.EspecialidadeId).ToListAsync(ct)).ToHashSet();
        var novos = new List<GradeTurno>();
        foreach (var dia in (a.Turnos ?? []).GroupBy(t => t.DiaSemana))
        {
            if (dia.Key is < 0 or > 6) throw new RegraDeNegocioException("Dia da semana vai de 0 (domingo) a 6 (sábado).");
            var pedidos = dia.ToList();
            var horarios = Turnos(pedidos.Select(t => new Horario(t.Inicio, t.Fim)), NomeDoDia(dia.Key));
            foreach (var h in horarios)
            {
                // Turnos() ordena; o extra (especialidade, sala) vem do pedido com o mesmo horário.
                var p = pedidos.First(t => HoraDe(t.Inicio) == h.Inicio && HoraDe(t.Fim) == h.Fim);
                if (p.EspecialidadeId is { } esp && !dele.Contains(esp))
                    throw new RegraDeNegocioException($"Turno de {NomeDoDia(dia.Key)} ({Hora(h.Inicio)}–{Hora(h.Fim)}): a especialidade não é deste profissional. Ligue a especialidade em Cadastros ou escolha \"Todas\".");
                var sala = string.IsNullOrWhiteSpace(p.Sala) ? null : p.Sala.Trim();
                if (sala?.Length > Profissional.SalaMaxima)
                    throw new RegraDeNegocioException($"Sala com no máximo {Profissional.SalaMaxima} caracteres.");
                novos.Add(new GradeTurno
                {
                    ProfissionalId = profissionalId, DiaSemana = dia.Key, Inicio = h.Inicio, Fim = h.Fim,
                    EspecialidadeId = p.EspecialidadeId, Sala = sala
                });
            }
        }
        return novos;
    }

    // ==================================================================== semana sugerida (implantação)
    private static readonly (string Inicio, string Fim)[] TurnosSugeridos = [("08:00", "12:00"), ("14:00", "18:00")];

    /// <summary>O ponto de partida: segunda a sexta, manhã e tarde; o sábado de manhã a clínica liga se atende.
    /// Quem já tem horário vem com o dele.</summary>
    public async Task<SemanaSugerida> SemanaSugeridaAsync(CancellationToken ct)
    {
        var hoje = await HojeAsync(ct);
        var turnos = (await db.GradeTurnos.AsNoTracking().OrderBy(g => g.DiaSemana).ThenBy(g => g.Inicio).ToListAsync(ct)).ToLookup(g => g.ProfissionalId);
        var profs = await db.Profissionais.AsNoTracking().Where(p => p.Ativo).OrderBy(p => p.Nome).Select(p => new { p.Id, p.Nome }).ToListAsync(ct);
        var ate = new DateOnly(hoje.Year + 1, 12, 31);
        var feriados = await db.Feriados.AsNoTracking().Where(f => f.Data >= hoje && f.Data <= ate).OrderBy(f => f.Data).ToListAsync(ct);
        var dias = feriados.Select(f => f.Data).ToHashSet();
        return new SemanaSugerida(
            Enumerable.Range(1, 5).SelectMany(d => TurnosSugeridos.Select(t => new TurnoSemanal(d, t.Inicio, t.Fim))).ToList(),
            [new TurnoSemanal(6, TurnosSugeridos[0].Inicio, TurnosSugeridos[0].Fim)],
            profs.Select(p => new ProfissionalNaSemana(p.Id, p.Nome,
                turnos[p.Id].Select(t => new TurnoSemanal(t.DiaSemana, Hora(t.Inicio), Hora(t.Fim), t.EspecialidadeId, t.Sala)).ToList())).ToList(),
            feriados.Select(f => new FeriadoDto(f.Id, Texto(f.Data), f.Nome)).ToList(),
            NacionaisDaquiParaFrente(hoje).All(f => dias.Contains(f.Data)));
    }

    /// <summary>Grava de uma vez a semana de quem foi marcado (a da clínica, ou a exceção da pessoa) e os
    /// feriados deste ano e do próximo. Tudo ou nada: um horário inválido e nada muda. Consulta já marcada
    /// não se cancela: volta na lista das afetadas.</summary>
    public async Task<SemanaAplicada> AplicarSemanaAsync(AplicacaoDaSemana semana, CancellationToken ct)
    {
        var pedidos = semana.Profissionais ?? [];
        if (pedidos.Select(p => p.ProfissionalId).Distinct().Count() != pedidos.Count) throw new RegraDeNegocioException("O mesmo profissional veio duas vezes.");
        var hoje = await HojeAsync(ct);
        var feriados = FeriadosPedidos(semana, hoje);
        if (pedidos.Count == 0 && feriados.Count == 0) throw new RegraDeNegocioException("Marque ao menos uma pessoa ou um feriado.");

        var grades = new List<(long Id, List<GradeTurno> Turnos)>();
        foreach (var p in pedidos)
        {
            var turnos = await TurnosNovosAsync(p.ProfissionalId, new AlteracaoGrade(p.Turnos ?? semana.Turnos), ct);
            if (turnos.Count == 0) throw new RegraDeNegocioException("Marque ao menos um dia de atendimento para cada pessoa.");
            grades.Add((p.ProfissionalId, turnos));
        }

        var criados = 0;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var ids = grades.Select(g => g.Id).ToList();
            await db.GradeTurnos.Where(g => ids.Contains(g.ProfissionalId)).ExecuteDeleteAsync(ct);
            foreach (var (id, turnos) in grades)
            {
                db.GradeTurnos.AddRange(turnos);
                ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.GradeAlterada, $"profissional:{id}");
            }
            // O que a clínica já cadastrou no dia fica como está.
            var datas = feriados.Select(f => f.Data).ToList();
            var existentes = (await db.Feriados.Where(f => datas.Contains(f.Data)).Select(f => f.Data).ToListAsync(ct)).ToHashSet();
            foreach (var (data, nome) in feriados.Where(f => !existentes.Contains(f.Data)))
            {
                db.Feriados.Add(new Feriado { Data = data, Nome = nome, CriadoEm = Agora() });
                criados++;
            }
            if (criados > 0) ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.FeriadoCriado, $"feriados:implantacao:{criados}");
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                throw new RegraDeNegocioException("Os feriados mudaram agora há pouco. Tente de novo. Nada foi gravado.", conflito: true);
            }
            await tx.CommitAsync(ct);
        }
        var afetadas = new Dictionary<long, ConsultaAfetada>();
        if (criados > 0)
        {
            await avisos.AgendaMudouAsync(contexto.ClinicaId, null);
            foreach (var a in await verificador.AfetadasAsync(null, hoje, null, ct)) afetadas.TryAdd(a.Id, a);
        }
        else
            foreach (var (id, _) in grades)
            {
                await avisos.AgendaMudouAsync(contexto.ClinicaId, id);
                foreach (var a in await verificador.AfetadasAsync(id, hoje, null, ct)) afetadas.TryAdd(a.Id, a);
            }
        return new SemanaAplicada(grades.Count, criados, afetadas.Values.OrderBy(a => a.Inicio).ToList());
    }

    private static IEnumerable<(DateOnly Data, string Nome)> NacionaisDaquiParaFrente(DateOnly hoje) =>
        CalculadoraFeriados.Nacionais(hoje.Year).Concat(CalculadoraFeriados.Nacionais(hoje.Year + 1)).Where(f => f.Data >= hoje);

    /// <summary>Uma data, um feriado. O municipal vence o nacional: é o nome que a clínica escreveu.</summary>
    private static List<(DateOnly Data, string Nome)> FeriadosPedidos(AplicacaoDaSemana semana, DateOnly hoje)
    {
        var lista = new List<(DateOnly Data, string Nome)>();
        foreach (var m in semana.FeriadosMunicipais ?? [])
        {
            var nome = Validacao.Nome(m.Nome, "nome do feriado da cidade");
            if (nome.Length > 80) throw new RegraDeNegocioException("O nome do feriado passa de 80 caracteres.");
            // 2000 é bissexto: 29/02 existe, e só entra nos anos que o têm.
            if (m.Mes is < 1 or > 12 || m.Dia < 1 || m.Dia > DateTime.DaysInMonth(2000, m.Mes))
                throw new RegraDeNegocioException($"A data de {nome} não existe. Use dia e mês, como 21/11.");
            for (var ano = hoje.Year; ano <= hoje.Year + 1; ano++)
                if (m.Dia <= DateTime.DaysInMonth(ano, m.Mes) && new DateOnly(ano, m.Mes, m.Dia) is var data && data >= hoje) lista.Add((data, nome));
        }
        if (semana.FeriadosNacionais) lista.AddRange(NacionaisDaquiParaFrente(hoje));
        return lista.DistinctBy(f => f.Data).ToList();
    }

    // ==================================================================== exceções de um dia
    public async Task<IReadOnlyList<ExcecaoDto>> ExcecoesAsync(long profissionalId, string? de, string? ate, CancellationToken ct)
    {
        await ProfissionalAsync(profissionalId, ct);
        var hoje = await HojeAsync(ct);
        var inicio = de is null ? hoje : Data(de);
        var fim = ate is null ? inicio.AddDays(365) : Data(ate);
        var lista = await db.ExcecoesGrade.AsNoTracking().Include(e => e.Turnos)
            .Where(e => e.ProfissionalId == profissionalId && e.Data >= inicio && e.Data <= fim)
            .OrderBy(e => e.Data).ToListAsync(ct);
        return lista.Select(Dto).ToList();
    }

    public async Task<ExcecaoDto> DefinirExcecaoAsync(long profissionalId, string data, DefinicaoExcecao d, CancellationToken ct)
    {
        await ProfissionalAsync(profissionalId, ct);
        var dia = Data(data);
        var turnos = Turnos(d.Turnos ?? [], "o dia");
        var motivo = Opcional(d.Motivo, 200, "motivo");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.ExcecoesGrade.Where(e => e.ProfissionalId == profissionalId && e.Data == dia).ExecuteDeleteAsync(ct);
        var excecao = new ExcecaoGrade
        {
            ProfissionalId = profissionalId, Data = dia, Motivo = motivo, CriadoEm = Agora(),
            Turnos = turnos.Select(t => new ExcecaoGradeTurno { Inicio = t.Inicio, Fim = t.Fim }).ToList()
        };
        db.ExcecoesGrade.Add(excecao);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ExcecaoGradeAlterada,
            $"profissional:{profissionalId}:{Texto(dia)}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, profissionalId);
        return Dto(excecao) with { ConsultasAfetadas = await verificador.AfetadasAsync(profissionalId, dia, dia, ct) };
    }

    public async Task RemoverExcecaoAsync(long profissionalId, string data, CancellationToken ct)
    {
        await ProfissionalAsync(profissionalId, ct);
        var dia = Data(data);
        var excecao = await db.ExcecoesGrade.FirstOrDefaultAsync(e => e.ProfissionalId == profissionalId && e.Data == dia, ct)
                      ?? throw new NaoEncontradoException("Não há exceção nesse dia.");
        db.ExcecoesGrade.Remove(excecao);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ExcecaoGradeRemovida,
            $"profissional:{profissionalId}:{Texto(dia)}");
        await db.SaveChangesAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, profissionalId);
    }

    // ==================================================================== bloqueios
    /// <summary>Os bloqueios que ainda valem (não terminaram, ou recorrentes ainda vigentes). Com
    /// profissional: os dele e os da clínica inteira, que também o atingem.</summary>
    public async Task<IReadOnlyList<BloqueioDto>> BloqueiosAsync(long? profissionalId, CancellationToken ct)
    {
        if (profissionalId is { } pid) await ProfissionalAsync(pid, ct);
        var fuso = await FusoAsync(ct);
        var agora = Agora();
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso));
        var lista = await db.Bloqueios.AsNoTracking()
            .Where(b => profissionalId == null || b.ProfissionalId == profissionalId || b.ProfissionalId == null)
            .Where(b => b.Fim > agora || (b.Recorrencia != RecorrenciaBloqueio.Nenhuma && (b.RecorrenteAte == null || b.RecorrenteAte >= hoje)))
            .OrderBy(b => b.Inicio).ToListAsync(ct);
        var nomes = await NomesAsync(lista, ct);
        return lista.Select(b => Dto(b, fuso, nomes)).ToList();
    }

    public async Task<BloqueioDto> CriarBloqueioAsync(NovoBloqueio n, CancellationToken ct)
    {
        if (n.ProfissionalId is { } pid) await ProfissionalAsync(pid, ct);
        var tipo = TextosGrade.Tipo.DoTexto(n.Tipo?.Trim().ToLowerInvariant())
                   ?? throw new RegraDeNegocioException("Tipo de bloqueio desconhecido. Use férias, congresso, sala ou outro.");
        var recorrencia = string.IsNullOrWhiteSpace(n.Recorrencia)
            ? RecorrenciaBloqueio.Nenhuma
            : TextosGrade.Recorrencia.DoTexto(n.Recorrencia.Trim().ToLowerInvariant())
              ?? throw new RegraDeNegocioException("Recorrência desconhecida. Use nenhuma, semanal ou anual.");
        var inicio = DataHora(n.Inicio, "início");
        var fim = DataHora(n.Fim, "fim");
        if (fim <= inicio) throw new RegraDeNegocioException("O bloqueio termina antes de começar.");
        if (recorrencia == RecorrenciaBloqueio.Semanal && fim - inicio > TimeSpan.FromDays(7))
            throw new RegraDeNegocioException("Bloqueio semanal dura no máximo 7 dias.");
        if (recorrencia == RecorrenciaBloqueio.Anual && fim - inicio > TimeSpan.FromDays(365))
            throw new RegraDeNegocioException("Bloqueio anual dura no máximo um ano.");
        DateOnly? ate = null;
        if (!string.IsNullOrWhiteSpace(n.RecorrenteAte))
        {
            if (recorrencia == RecorrenciaBloqueio.Nenhuma)
                throw new RegraDeNegocioException("Só bloqueio recorrente tem data final de repetição.");
            ate = Data(n.RecorrenteAte);
            if (ate < DateOnly.FromDateTime(inicio)) throw new RegraDeNegocioException("A repetição termina antes de começar.");
        }

        var fuso = await FusoAsync(ct);
        var b = new Bloqueio
        {
            ProfissionalId = n.ProfissionalId, Tipo = tipo, Recorrencia = recorrencia, RecorrenteAte = ate,
            Inicio = HorarioDaClinica.ParaUtc(inicio, fuso), Fim = HorarioDaClinica.ParaUtc(fim, fuso),
            Motivo = Opcional(n.Motivo, 200, "motivo"), CriadoEm = Agora(), CriadoPor = contexto.UsuarioId
        };
        db.Bloqueios.Add(b);
        await db.SaveChangesAsync(ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.BloqueioCriado, $"bloqueio:{b.Id}");
        await db.SaveChangesAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, b.ProfissionalId);
        // Nada se cancela: a lista volta para a recepção remarcar. Recorrente = até o horizonte.
        var afetadas = await verificador.AfetadasAsync(b.ProfissionalId, DateOnly.FromDateTime(inicio),
            recorrencia == RecorrenciaBloqueio.Nenhuma ? DateOnly.FromDateTime(fim) : null, ct);
        return Dto(b, fuso, await NomesAsync([b], ct)) with { ConsultasAfetadas = afetadas };
    }

    public async Task RemoverBloqueioAsync(long id, CancellationToken ct)
    {
        var b = await db.Bloqueios.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        db.Bloqueios.Remove(b);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.BloqueioRemovido, $"bloqueio:{id}");
        await db.SaveChangesAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, b.ProfissionalId);
    }

    // ==================================================================== feriados
    public async Task<IReadOnlyList<FeriadoDto>> FeriadosAsync(int? ano, CancellationToken ct)
    {
        var a = ano ?? (await HojeAsync(ct)).Year;
        var de = new DateOnly(a, 1, 1);
        var ate = new DateOnly(a, 12, 31);
        return await db.Feriados.AsNoTracking().Where(f => f.Data >= de && f.Data <= ate).OrderBy(f => f.Data)
            .Select(f => new FeriadoDto(f.Id, Texto(f.Data), f.Nome)).ToListAsync(ct);
    }

    public async Task<FeriadoDto> CriarFeriadoAsync(NovoFeriado n, CancellationToken ct)
    {
        var dia = Data(n.Data);
        var nome = Validacao.Nome(n.Nome, "nome do feriado");
        if (nome.Length > 80) throw new RegraDeNegocioException("O nome do feriado passa de 80 caracteres.");
        if (await db.Feriados.AnyAsync(f => f.Data == dia, ct))
            throw new RegraDeNegocioException("Já há um feriado nesse dia.", conflito: true);
        var f = new Feriado { Data = dia, Nome = nome, CriadoEm = Agora() };
        db.Feriados.Add(f);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RegraDeNegocioException("Já há um feriado nesse dia.", conflito: true);
        }
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.FeriadoCriado, $"feriado:{Texto(dia)}");
        await db.SaveChangesAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, null);
        return new FeriadoDto(f.Id, Texto(f.Data), f.Nome, await verificador.AfetadasAsync(null, dia, dia, ct));
    }

    /// <summary>Os nacionais do ano que a clínica ainda não tem. O que ela já cadastrou no dia fica.</summary>
    public async Task<IReadOnlyList<FeriadoDto>> ImportarFeriadosAsync(int ano, CancellationToken ct)
    {
        if (ano is < 2000 or > 2100) throw new RegraDeNegocioException("Ano fora do intervalo.");
        var de = new DateOnly(ano, 1, 1);
        var ate = new DateOnly(ano, 12, 31);
        var existentes = (await db.Feriados.Where(f => f.Data >= de && f.Data <= ate).Select(f => f.Data).ToListAsync(ct)).ToHashSet();
        var novos = CalculadoraFeriados.Nacionais(ano).Where(f => !existentes.Contains(f.Data))
            .Select(f => new Feriado { Data = f.Data, Nome = f.Nome, CriadoEm = Agora() }).ToList();
        if (novos.Count == 0) return [];
        db.Feriados.AddRange(novos);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.FeriadoCriado, $"feriados:nacionais:{ano}");
        await db.SaveChangesAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, null);
        var lista = new List<FeriadoDto>();
        foreach (var f in novos)
            lista.Add(new FeriadoDto(f.Id, Texto(f.Data), f.Nome, await verificador.AfetadasAsync(null, f.Data, f.Data, ct)));
        return lista;
    }

    public async Task RemoverFeriadoAsync(long id, CancellationToken ct)
    {
        var f = await db.Feriados.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        db.Feriados.Remove(f);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.FeriadoRemovido, $"feriado:{Texto(f.Data)}");
        await db.SaveChangesAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, null);
    }

    // ==================================================================== o dia montado
    public async Task<DisponibilidadeDoDia> DisponibilidadeAsync(long profissionalId, string data, CancellationToken ct)
    {
        await ProfissionalAsync(profissionalId, ct);
        var dia = Data(data);
        var d = (await leitor.DiasAsync(profissionalId, dia, dia, await leitor.FusoAsync(ct), ct))[0];
        return new DisponibilidadeDoDia(Texto(dia), d.Feriado is not null, d.Feriado, d.Excecao,
            d.Turnos.Select(Horario).ToList(), d.Livre.Select(Horario).ToList());
    }

    // ==================================================================== quem atende hoje
    /// <summary>Cada profissional ativo e como fica o dia de hoje dele: turnos (grade ou exceção),
    /// o que sobra depois dos bloqueios, feriado e sala.</summary>
    public async Task<QuemAtendeHojeDto> QuemAtendeHojeAsync(CancellationToken ct)
    {
        var hoje = await HojeAsync(ct);
        var fuso = await leitor.FusoAsync(ct);
        var profs = await db.Profissionais.AsNoTracking().Where(p => p.Ativo).OrderBy(p => p.Nome).ToListAsync(ct);
        var linhas = new List<ProfissionalHojeDto>();
        foreach (var p in profs)
        {
            var d = (await leitor.DiasAsync(p.Id, hoje, hoje, fuso, ct))[0];
            var turnos = d.Turnos.Select(Horario).ToList();
            var livre = d.Livre.Select(Horario).ToList();
            var situacao = d.Feriado is not null ? "feriado" : turnos.Count == 0 ? "folga" : livre.Count == 0 ? "bloqueado" : "atende";
            linhas.Add(new ProfissionalHojeDto(p.Id, p.Nome, p.Cor, situacao, d.Excecao, d.Feriado, turnos, livre, p.Sala));
        }
        return new QuemAtendeHojeDto(Texto(hoje), linhas);
    }

    // ==================================================================== apoio
    private async Task ProfissionalAsync(long id, CancellationToken ct)
    {
        if (!await db.Profissionais.AsNoTracking().AnyAsync(p => p.Id == id, ct))
            throw new NaoEncontradoException("Profissional não encontrado.");
    }

    private async Task<string> FusoAsync(CancellationToken ct) =>
        await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException();

    private async Task<DateOnly> HojeAsync(CancellationToken ct) =>
        DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(Agora(), await FusoAsync(ct)));

    private async Task<Dictionary<long, string>> NomesAsync(IEnumerable<Bloqueio> lista, CancellationToken ct)
    {
        var ids = lista.Where(b => b.ProfissionalId != null).Select(b => b.ProfissionalId!.Value).Distinct().ToList();
        return await db.Profissionais.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Nome, ct);
    }

    /// <summary>Turnos de um dia: horário válido, de 5 em 5, sem sobrepor, no máximo seis.</summary>
    private static List<(TimeOnly Inicio, TimeOnly Fim)> Turnos(IEnumerable<Horario> horarios, string dia)
    {
        var lista = horarios.Select(h => (Inicio: HoraDe(h.Inicio), Fim: HoraDe(h.Fim))).OrderBy(t => t.Inicio).ToList();
        if (lista.Count > MaxTurnosPorDia) throw new RegraDeNegocioException($"No máximo {MaxTurnosPorDia} turnos por dia.");
        for (var i = 0; i < lista.Count; i++)
        {
            if (lista[i].Fim <= lista[i].Inicio)
                throw new RegraDeNegocioException($"Turno de {dia} termina antes de começar ({Hora(lista[i].Inicio)}–{Hora(lista[i].Fim)}).");
            if (i > 0 && lista[i].Inicio < lista[i - 1].Fim)
                throw new RegraDeNegocioException($"Turnos de {dia} se sobrepõem.");
        }
        return lista;
    }

    private static TimeOnly HoraDe(string? texto)
    {
        if (!TimeOnly.TryParseExact(texto?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var h))
            throw new RegraDeNegocioException("Hora inválida. Use HH:mm, como 08:30.");
        if (h.Minute % 5 != 0) throw new RegraDeNegocioException("A hora vai de 5 em 5 minutos.");
        return h;
    }

    private static DateOnly Data(string? texto) =>
        DateOnly.TryParseExact(texto?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new RegraDeNegocioException("Data inválida. Use AAAA-MM-DD.");

    private static DateTime DataHora(string? texto, string campo)
    {
        if (!DateTime.TryParseExact(texto?.Trim(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            throw new RegraDeNegocioException($"Data e hora de {campo} inválidas. Use AAAA-MM-DDTHH:mm.");
        return d;
    }

    private static string? Opcional(string? valor, int max, string campo)
    {
        var limpo = valor?.Trim();
        if (string.IsNullOrEmpty(limpo)) return null;
        if (limpo.Length > max) throw new RegraDeNegocioException($"O {campo} passa de {max} caracteres.");
        return limpo;
    }

    private static string NomeDoDia(int d) =>
        new[] { "domingo", "segunda", "terça", "quarta", "quinta", "sexta", "sábado" }[d];

    private DateTime Agora() => relogio.GetUtcNow().UtcDateTime;
    private static string Hora(TimeOnly h) => h.ToString("HH:mm", CultureInfo.InvariantCulture);
    private static string Texto(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Local(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
    private static Horario Horario(IntervaloLocal i) => new(i.Inicio.ToString("HH:mm", CultureInfo.InvariantCulture),
        i.Fim.Date > i.Inicio.Date && i.Fim.TimeOfDay == TimeSpan.Zero ? "24:00" : i.Fim.ToString("HH:mm", CultureInfo.InvariantCulture));

    private static ExcecaoDto Dto(ExcecaoGrade e) => new(Texto(e.Data), e.Motivo,
        e.Turnos.OrderBy(t => t.Inicio).Select(t => new Horario(Hora(t.Inicio), Hora(t.Fim))).ToList());

    private static BloqueioDto Dto(Bloqueio b, string fuso, Dictionary<long, string> nomes) => new(
        b.Id, b.ProfissionalId, b.ProfissionalId is { } p && nomes.TryGetValue(p, out var n) ? n : null,
        TextosGrade.Tipo.Texto(b.Tipo),
        Local(HorarioDaClinica.ParaLocal(b.Inicio, fuso)), Local(HorarioDaClinica.ParaLocal(b.Fim, fuso)),
        b.Motivo, TextosGrade.Recorrencia.Texto(b.Recorrencia), b.RecorrenteAte is { } a ? Texto(a) : null);
}
