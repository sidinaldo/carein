using System.Net;
using System.Net.Http.Json;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>Grade por especialidade e sala (pedido do Muse e do Sidinaldo, 2026-12-19). Os critérios:
/// médico com duas especialidades em turnos diferentes só aparece nos horários certos de cada uma
/// (recepção e portal); turno sem especialidade vale para todas; a especialidade do turno precisa ser
/// do profissional; a trava anti-duplo segue por profissional. Sala: a do profissional, a do turno
/// quando sobrescrita, e nenhuma quando não há.</summary>
[Collection("banco")]
public sealed class GradePorEspecialidadeHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Id(long id);
    private sealed record Horario(string Inicio, string Fim);
    private sealed record Dia(string Data, List<Horario> Horarios);
    private sealed record Oferta(List<Dia> Dias);
    private sealed record Turno(int DiaSemana, string Inicio, string Fim, long? EspecialidadeId, string? Sala);
    private sealed record Grade(List<Turno> Turnos);
    private sealed record HorarioP(long ProfissionalId, string Inicio);
    private sealed record DiaP(string Data, List<HorarioP> Horarios);
    private sealed record HorariosP(List<DiaP> Dias);
    private sealed record Chamada(string Paciente, string Profissional, string Hora, string? Sala);
    private sealed record Tela(Chamada? Atual, List<Chamada> Anteriores);
    private sealed record Criado(string Token);
    private sealed record Item(long ConsultaId, string Paciente, string? Sala);
    private sealed record Sala(List<Item> AChegar, List<Item> NaSala, List<Item> EmAtendimento);

    private static async Task<T> Ler<T>(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Uma segunda dentro da janela do portal (até 30 dias), e a terça seguinte.</summary>
    private static (string Segunda, string Terca) Dias()
    {
        var d = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(3);
        while (d.DayOfWeek != DayOfWeek.Monday) d = d.AddDays(1);
        return (d.ToString("yyyy-MM-dd"), d.AddDays(1).ToString("yyyy-MM-dd"));
    }

    private async Task<(Semente.ClinicaSemeada c, HttpClient dono, long prof, long cardio, long geral)> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var cardio = (await Ler<Id>(await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Cardiologia" }), HttpStatusCode.Created)).id;
        var geral = (await Ler<Id>(await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Clínica geral" }), HttpStatusCode.Created)).id;
        var prof = (await Ler<Id>(await dono.PostAsJsonAsync("/api/profissionais", new
        {
            nome = "Dr. Duas Especialidades", duracaoPadraoMinutos = 60, especialidadeIds = new[] { cardio, geral }
        }), HttpStatusCode.Created)).id;
        // Segunda: Cardiologia de manhã, Clínica geral à tarde. Terça: turno sem especialidade (todas).
        await Ler<Grade>(await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade", new
        {
            turnos = new object[]
            {
                new { diaSemana = 1, inicio = "08:00", fim = "10:00", especialidadeId = cardio },
                new { diaSemana = 1, inicio = "14:00", fim = "16:00", especialidadeId = geral },
                new { diaSemana = 2, inicio = "08:00", fim = "09:00" }
            }
        }));
        return (c, dono, prof, cardio, geral);
    }

    private static string[] Inicios(Oferta o, string data) => o.Dias.Single(d => d.Data == data).Horarios.Select(h => h.Inicio).ToArray();

    [Fact]
    public async Task MEDICO_COM_DUAS_ESPECIALIDADES_SO_APARECE_NOS_HORARIOS_DE_CADA_UMA()
    {
        var (_, dono, prof, cardio, geral) = await PreparaAsync("GradeEsp");
        var (seg, ter) = Dias();
        string Url(long? esp) => $"/api/profissionais/{prof}/horarios?de={seg}&ate={ter}" + (esp is { } e ? $"&especialidadeId={e}" : "");

        var deCardio = await Ler<Oferta>(await dono.GetAsync(Url(cardio)));
        Assert.Equal(["08:00", "09:00"], Inicios(deCardio, seg));
        Assert.Equal(["08:00"], Inicios(deCardio, ter)); // turno sem especialidade vale para todas

        var deGeral = await Ler<Oferta>(await dono.GetAsync(Url(geral)));
        Assert.Equal(["14:00", "15:00"], Inicios(deGeral, seg));
        Assert.Equal(["08:00"], Inicios(deGeral, ter));

        // Recepção em "Todas": a grade inteira, como antes.
        var todas = await Ler<Oferta>(await dono.GetAsync(Url(null)));
        Assert.Equal(["08:00", "09:00", "14:00", "15:00"], Inicios(todas, seg));

        // Marcar Cardiologia à tarde (turno de Clínica geral) é fora da grade; sem especialidade, cabe.
        var pac = (await Ler<Id>(await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Paciente Especialidade" }), HttpStatusCode.Created)).id;
        var errada = await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = pac, inicio = $"{seg}T14:00", especialidadeId = cardio });
        Assert.Equal(HttpStatusCode.Conflict, errada.StatusCode);
        Assert.Contains("fora_da_grade", await errada.Content.ReadAsStringAsync());
        var conf = await dono.GetFromJsonAsync<Dictionary<string, object>>($"/api/profissionais/{prof}/conferir?inicio={seg}T14:00&especialidadeId={cardio}");
        Assert.Equal("False", conf!["livre"].ToString());

        Assert.Equal(HttpStatusCode.Created, (await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = pac, inicio = $"{seg}T14:00", especialidadeId = geral })).StatusCode);

        // A trava anti-duplo é do profissional: o mesmo horário por outra especialidade não entra.
        var pac2 = (await Ler<Id>(await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Outro Paciente" }), HttpStatusCode.Created)).id;
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = pac2, inicio = $"{seg}T14:00" })).StatusCode);
    }

    [Fact]
    public async Task PORTAL_SO_OFERECE_E_SO_ACEITA_OS_TURNOS_DA_ESPECIALIDADE_ESCOLHIDA()
    {
        var (c, dono, prof, cardio, geral) = await PreparaAsync("PortalEsp");
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = "Clínica PortalEsp", fusoHorario = "America/Fortaleza", portalAtivo = true }))
            .EnsureSuccessStatusCode();
        var (seg, _) = Dias();
        var anonimo = api.CreateClient();
        async Task<string[]> Oferta(long esp) => (await Ler<HorariosP>(await anonimo.GetAsync(
                $"/api/portal/{c.Slug}/horarios?de={seg}&especialidadeId={esp}")))
            .Dias.SingleOrDefault(d => d.Data == seg)?.Horarios.Select(h => h.Inicio).ToArray() ?? [];

        Assert.Equal(["08:00", "09:00"], await Oferta(cardio));
        Assert.Equal(["14:00", "15:00"], await Oferta(geral));

        var foraDoTurno = await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", new
        {
            profissionalId = prof, inicio = $"{seg}T14:00", nome = "Joana Portal", whatsapp = "(84) 99777-2222", especialidadeId = cardio
        });
        Assert.Equal(HttpStatusCode.Conflict, foraDoTurno.StatusCode);

        var certo = await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", new
        {
            profissionalId = prof, inicio = $"{seg}T08:00", nome = "Joana Portal", whatsapp = "(84) 99777-2222", especialidadeId = cardio
        });
        Assert.True(certo.IsSuccessStatusCode, await certo.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ESPECIALIDADE_DO_TURNO_PRECISA_SER_DO_PROFISSIONAL_E_NAO_SAI_ENQUANTO_ESTA_NA_GRADE()
    {
        var (_, dono, prof, cardio, geral) = await PreparaAsync("GradeEspRegra");
        var outra = (await Ler<Id>(await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Pediatria" }), HttpStatusCode.Created)).id;

        var alheia = await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade", new
        {
            turnos = new[] { new { diaSemana = 3, inicio = "08:00", fim = "10:00", especialidadeId = outra } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, alheia.StatusCode);
        Assert.Contains("não é deste profissional", await alheia.Content.ReadAsStringAsync());

        // Tirar Cardiologia do profissional com turno ligado a ela: recusa explicada, nada muda.
        var tirar = await dono.PutAsJsonAsync($"/api/profissionais/{prof}", new
        {
            nome = "Dr. Duas Especialidades", duracaoPadraoMinutos = 60, cor = "#2b6cb0", especialidadeIds = new[] { geral }, ativo = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, tirar.StatusCode);
        Assert.Contains("Cardiologia", await tirar.Content.ReadAsStringAsync());
        var grade = await Ler<Grade>(await dono.GetAsync($"/api/profissionais/{prof}/grade"));
        Assert.Contains(grade.Turnos, t => t.EspecialidadeId == cardio);
    }

    // ============================================================ sala
    private static string FusoDoMeioDia()
    {
        var d = 12 - DateTime.UtcNow.Hour;
        return d == 0 ? "Etc/GMT" : $"Etc/GMT{(d > 0 ? "-" : "+")}{Math.Abs(d)}";
    }

    [Fact]
    public async Task TV_E_SALA_DE_ESPERA_MOSTRAM_A_SALA_DO_PROFISSIONAL_A_DO_TURNO_OU_NENHUMA()
    {
        var c = await Semente.ClinicaAsync("SalaTv");
        var dono = await api.ComoAsync(c.Dono.Email);
        var fuso = FusoDoMeioDia();
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = "Clínica SalaTv", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var hoje = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(fuso))).ToString("yyyy-MM-dd");

        var comSala = (await Ler<Id>(await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Com Sala", duracaoPadraoMinutos = 30, sala = "Sala 2" }),
            HttpStatusCode.Created)).id;
        var semSala = (await Ler<Id>(await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Sem Sala", duracaoPadraoMinutos = 30 }),
            HttpStatusCode.Created)).id;
        // Até 15h na sala do profissional; das 15h em diante na Sala 5 (sobrescrita no turno). O fuso
        // põe "agora" perto do meio-dia: os horários abaixo ainda não passaram.
        await Ler<Grade>(await dono.PutAsJsonAsync($"/api/profissionais/{comSala}/grade", new
        {
            turnos = Enumerable.Range(0, 7).SelectMany(d => new object[]
            {
                new { diaSemana = d, inicio = "06:00", fim = "15:00" },
                new { diaSemana = d, inicio = "15:00", fim = "20:00", sala = "Sala 5" }
            })
        }));
        await Ler<Grade>(await dono.PutAsJsonAsync($"/api/profissionais/{semSala}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "06:00", fim = "20:00" })
        }));

        async Task<long> Chamar(long prof, string nome, string hora)
        {
            var pac = (await Ler<Id>(await dono.PostAsJsonAsync("/api/pacientes", new { nome }), HttpStatusCode.Created)).id;
            var id = (await Ler<Id>(await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = pac, inicio = $"{hoje}T{hora}" }),
                HttpStatusCode.Created)).id;
            (await dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
            (await dono.PostAsync($"/api/consultas/{id}/chamar", null)).EnsureSuccessStatusCode();
            await Task.Delay(20);
            return id;
        }
        var turno = await Chamar(comSala, "Ana Turno", "15:00");
        var doProf = await Chamar(comSala, "Bia Prof", "14:00");
        var nenhuma = await Chamar(semSala, "Caio Semsala", "15:30");

        var criado = await Ler<Criado>(await dono.PostAsJsonAsync("/api/paineis-tv", new { nome = "TV" }), HttpStatusCode.Created);
        var tela = await Ler<Tela>(await api.CreateClient().PostAsJsonAsync("/api/tv/chamadas", new { token = criado.Token }));
        Assert.Equal("Caio S.", tela.Atual!.Paciente);
        Assert.Null(tela.Atual.Sala);
        Assert.Equal("Sala 2", tela.Anteriores.Single(a => a.Paciente == "Bia P.").Sala);
        Assert.Equal("Sala 5", tela.Anteriores.Single(a => a.Paciente == "Ana T.").Sala);

        var sala = await Ler<Sala>(await dono.GetAsync("/api/sala-de-espera"));
        var itens = sala.AChegar.Concat(sala.NaSala).Concat(sala.EmAtendimento).ToDictionary(i => i.ConsultaId);
        Assert.Equal("Sala 5", itens[turno].Sala);
        Assert.Equal("Sala 2", itens[doProf].Sala);
        Assert.Null(itens[nenhuma].Sala);
    }
}
