using System.Net;
using System.Net.Http.Json;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Tests.Http;

/// <summary>Fase 2, bloco 3: grade semanal, exceção de um dia, bloqueios (pontuais e recorrentes) e
/// feriados — pela API, com a hora sempre no fuso da clínica.</summary>
[Collection("banco")]
public sealed class GradeHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id, string Cor);
    private sealed record Turno(int DiaSemana, string Inicio, string Fim);
    private sealed record Grade(long ProfissionalId, List<Turno> Turnos);
    private sealed record Horario(string Inicio, string Fim);
    private sealed record Dia(string Data, bool Feriado, string? NomeFeriado, bool Excecao, List<Horario> Turnos, List<Horario> Livre);
    private sealed record Bloq(long Id, long? ProfissionalId, string Tipo, string Inicio, string Fim, string Recorrencia);
    private sealed record Fer(long Id, string Data, string Nome);
    private sealed record Passo(string Codigo, bool Feito);
    private sealed record Onboarding(List<Passo> Passos);

    // Segunda-feira, em 2030 (sempre no futuro para o teste).
    private const string Segunda = "2030-03-04";

    private static readonly object SemanaPadrao = new
    {
        turnos = new[]
        {
            new { diaSemana = 1, inicio = "08:00", fim = "12:00" }, new { diaSemana = 1, inicio = "14:00", fim = "18:00" },
            new { diaSemana = 5, inicio = "08:00", fim = "12:00" }
        }
    };

    private async Task<(Semente.ClinicaSemeada c, HttpClient dono, long prof)> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Grade" })).Content.ReadFromJsonAsync<Prof>())!;
        Assert.Equal(HttpStatusCode.OK, (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", SemanaPadrao)).StatusCode);
        return (c, dono, p.Id);
    }

    private static Task<Dia?> DiaAsync(HttpClient h, long prof, string data) =>
        h.GetFromJsonAsync<Dia>($"/api/profissionais/{prof}/disponibilidade?data={data}");

    [Fact]
    public async Task GRADE_COM_ALMOCO_E_RECUSA_DE_TURNO_SOBREPOSTO_OU_QUEBRADO()
    {
        var (_, dono, prof) = await PreparaAsync("Grade");
        var g = await dono.GetFromJsonAsync<Grade>($"/api/profissionais/{prof}/grade");
        Assert.Equal(3, g!.Turnos.Count);

        var dia = await DiaAsync(dono, prof, Segunda);
        Assert.Equal([new("08:00", "12:00"), new Horario("14:00", "18:00")], dia!.Livre);
        Assert.Empty((await DiaAsync(dono, prof, "2030-03-05"))!.Turnos); // terça: sem grade

        var sobreposto = await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade", new
        {
            turnos = new[] { new { diaSemana = 2, inicio = "08:00", fim = "12:00" }, new { diaSemana = 2, inicio = "11:00", fim = "13:00" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, sobreposto.StatusCode);
        Assert.Contains("sobrepõem", await sobreposto.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade",
            new { turnos = new[] { new { diaSemana = 2, inicio = "08:07", fim = "12:00" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade",
            new { turnos = new[] { new { diaSemana = 7, inicio = "08:00", fim = "12:00" } } })).StatusCode);

        // A recusa não mexeu na grade.
        Assert.Equal(3, (await dono.GetFromJsonAsync<Grade>($"/api/profissionais/{prof}/grade"))!.Turnos.Count);
    }

    private sealed record ProfHoje(long Id, string Nome, string Situacao, List<Horario> Turnos, List<Horario> Livre);
    private sealed record Hoje(string Data, List<ProfHoje> Profissionais);

    [Fact]
    public async Task QUEM_ATENDE_HOJE_MOSTRA_TURNOS_DE_HOJE_E_FOLGA_DE_QUEM_NAO_ATENDE()
    {
        var (c, dono, prof) = await PreparaAsync("GradeHoje");
        var outro = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Folga" })).Content.ReadFromJsonAsync<Prof>())!;
        var hoje = (await dono.GetFromJsonAsync<Hoje>("/api/grade/hoje"))!;
        var diaSemana = (int)DateOnly.Parse(hoje.Data).DayOfWeek;
        var semana = new System.Collections.Generic.Dictionary<int, int> { [1] = 2, [5] = 1 };
        var dela = hoje.Profissionais.Single(p => p.Id == prof);
        Assert.Equal(semana.GetValueOrDefault(diaSemana), dela.Turnos.Count);
        Assert.Equal(dela.Turnos.Count == 0 ? "folga" : "atende", dela.Situacao);
        Assert.Equal("folga", hoje.Profissionais.Single(p => p.Id == outro.Id).Situacao);

        // Outra clínica não vê os profissionais desta.
        var b = await Semente.ClinicaAsync("GradeHojeB");
        var donoB = await api.ComoAsync(b.Dono.Email);
        Assert.DoesNotContain((await donoB.GetFromJsonAsync<Hoje>("/api/grade/hoje"))!.Profissionais, p => p.Id == prof);
    }

    [Fact]
    public async Task EXCECAO_DE_UM_DIA_NAO_APAGA_A_GRADE_E_SAI_SEM_DEIXAR_RASTRO()
    {
        var (_, dono, prof) = await PreparaAsync("Excecao");

        var soManha = await dono.PutAsJsonAsync($"/api/profissionais/{prof}/excecoes/{Segunda}",
            new { motivo = "Reunião", turnos = new[] { new { inicio = "08:00", fim = "11:00" } } });
        Assert.Equal(HttpStatusCode.OK, soManha.StatusCode);
        var dia = await DiaAsync(dono, prof, Segunda);
        Assert.True(dia!.Excecao);
        Assert.Equal([new Horario("08:00", "11:00")], dia.Livre);

        // A segunda seguinte segue a grade.
        Assert.Equal(2, (await DiaAsync(dono, prof, "2030-03-11"))!.Livre.Count);

        // Sem turno: não atende no dia.
        await dono.PutAsJsonAsync($"/api/profissionais/{prof}/excecoes/{Segunda}", new { motivo = "Folga" });
        Assert.Empty((await DiaAsync(dono, prof, Segunda))!.Livre);

        Assert.Equal(HttpStatusCode.NoContent, (await dono.DeleteAsync($"/api/profissionais/{prof}/excecoes/{Segunda}")).StatusCode);
        Assert.Equal(2, (await DiaAsync(dono, prof, Segunda))!.Livre.Count);
    }

    [Fact]
    public async Task BLOQUEIO_PONTUAL_E_SEMANAL_RECORTAM_NA_HORA_DA_CLINICA()
    {
        var (_, dono, prof) = await PreparaAsync("Bloq");

        var pontual = await dono.PostAsJsonAsync("/api/bloqueios", new
        {
            profissionalId = prof, tipo = "congresso", inicio = $"{Segunda}T10:00", fim = $"{Segunda}T15:00", motivo = "Congresso"
        });
        Assert.Equal(HttpStatusCode.Created, pontual.StatusCode);
        var b = (await pontual.Content.ReadFromJsonAsync<Bloq>())!;
        Assert.Equal($"{Segunda}T10:00", b.Inicio); // volta na hora local, não em UTC

        Assert.Equal([new("08:00", "10:00"), new Horario("15:00", "18:00")], (await DiaAsync(dono, prof, Segunda))!.Livre);

        // Toda segunda das 16h às 18h, até o fim de março.
        Assert.Equal(HttpStatusCode.Created, (await dono.PostAsJsonAsync("/api/bloqueios", new
        {
            profissionalId = prof, tipo = "outro", inicio = $"{Segunda}T16:00", fim = $"{Segunda}T18:00",
            recorrencia = "semanal", recorrenteAte = "2030-03-31"
        })).StatusCode);
        Assert.Equal([new("08:00", "12:00"), new Horario("14:00", "16:00")], (await DiaAsync(dono, prof, "2030-03-18"))!.Livre);
        Assert.Equal([new("08:00", "12:00"), new Horario("14:00", "18:00")], (await DiaAsync(dono, prof, "2030-04-01"))!.Livre);

        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync("/api/bloqueios", new
        { tipo = "ferias", inicio = $"{Segunda}T10:00", fim = $"{Segunda}T09:00" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync("/api/bloqueios", new
        { tipo = "viagem", inicio = $"{Segunda}T10:00", fim = $"{Segunda}T11:00" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await dono.DeleteAsync($"/api/bloqueios/{b.Id}")).StatusCode);
        Assert.Equal(2, (await DiaAsync(dono, prof, Segunda))!.Livre.Count);
    }

    [Fact]
    public async Task BLOQUEIO_DA_CLINICA_INTEIRA_E_FERIADO_FECHAM_PARA_TODOS()
    {
        var (_, dono, prof) = await PreparaAsync("Fer");

        await dono.PostAsJsonAsync("/api/bloqueios", new { tipo = "sala", inicio = $"{Segunda}T08:00", fim = $"{Segunda}T09:00", motivo = "Dedetização" });
        Assert.Equal("09:00", (await DiaAsync(dono, prof, Segunda))!.Livre[0].Inicio);

        var importados = await (await dono.PostAsJsonAsync("/api/feriados/importar", new { ano = 2030 })).Content.ReadFromJsonAsync<List<Fer>>();
        Assert.Equal(13, importados!.Count);
        // De novo: nada a importar (o que existe fica).
        Assert.Empty((await (await dono.PostAsJsonAsync("/api/feriados/importar", new { ano = 2030 })).Content.ReadFromJsonAsync<List<Fer>>())!);

        // Carnaval de 2030 = 04/03 (segunda).
        var dia = await DiaAsync(dono, prof, Segunda);
        Assert.True(dia!.Feriado);
        Assert.Empty(dia.Livre);

        var carnaval = importados.First(f => f.Data == Segunda);
        Assert.Equal(HttpStatusCode.NoContent, (await dono.DeleteAsync($"/api/feriados/{carnaval.Id}")).StatusCode);
        Assert.False((await DiaAsync(dono, prof, Segunda))!.Feriado);

        Assert.Equal(HttpStatusCode.Created, (await dono.PostAsJsonAsync("/api/feriados", new { data = Segunda, nome = "Aniversário da cidade" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync("/api/feriados", new { data = Segunda, nome = "Outro" })).StatusCode);
    }

    [Fact]
    public async Task RECEPCAO_MONTA_GRADE_MEDICO_SO_VE_E_OUTRA_CLINICA_E_404()
    {
        var (c, _, prof) = await PreparaAsync("GradePerm");
        var medico = await api.ComoAsync(c.Medico.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        Assert.Equal(HttpStatusCode.OK, (await medico.GetAsync($"/api/profissionais/{prof}/grade")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PutAsJsonAsync($"/api/profissionais/{prof}/grade", SemanaPadrao)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PostAsJsonAsync("/api/feriados/importar", new { ano = 2030 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recepcao.PutAsJsonAsync($"/api/profissionais/{prof}/grade", SemanaPadrao)).StatusCode);

        var outra = await Semente.ClinicaAsync("GradeOutra");
        var donoB = await api.ComoAsync(outra.Dono.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/profissionais/{prof}/grade")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PutAsJsonAsync($"/api/profissionais/{prof}/grade", SemanaPadrao)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PostAsJsonAsync("/api/bloqueios",
            new { profissionalId = prof, tipo = "ferias", inicio = $"{Segunda}T08:00", fim = $"{Segunda}T09:00" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/profissionais/{prof}/disponibilidade?data={Segunda}")).StatusCode);

        // O banco recusa turno de B apontando para profissional de A.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO grade_turnos (clinica_id, profissional_id, dia_semana, inicio, fim) VALUES ({outra.Id}, {prof}, 1, '08:00', '09:00')"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
        var ex2 = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO grade_turnos (clinica_id, profissional_id, dia_semana, inicio, fim) VALUES ({c.Id}, {prof}, 1, '09:00', '08:00')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ex2.SqlState);
    }

    [Fact]
    public async Task PRIMEIROS_PASSOS_ACENDEM_A_GRADE()
    {
        var c = await Semente.ClinicaAsync("PassoGrade");
        var dono = await api.ComoAsync(c.Dono.Email);
        bool Grade(Onboarding o) => o.Passos.Single(p => p.Codigo == "grade").Feito;
        Assert.False(Grade((await dono.GetFromJsonAsync<Onboarding>("/api/clinica/primeiros-passos"))!));
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Passo" })).Content.ReadFromJsonAsync<Prof>())!;
        await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", SemanaPadrao);
        Assert.True(Grade((await dono.GetFromJsonAsync<Onboarding>("/api/clinica/primeiros-passos"))!));
    }
}
