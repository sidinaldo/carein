using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Tempo;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>Fase 2, bloco 4: o motor de slots pela API — duração do tipo, bloqueio, feriado, antecedência
/// da clínica, conferência de um horário e isolamento.</summary>
[Collection("banco")]
public sealed class HorariosHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Tipo(long Id);
    private sealed record Horario(string Inicio, string Fim);
    private sealed record Dia(string Data, List<Horario> Horarios);
    private sealed record Oferta(long ProfissionalId, int DuracaoMinutos, int AntecedenciaMinimaMinutos, List<Dia> Dias);
    private sealed record Conflito(string Motivo, string Descricao);
    private sealed record Conferencia(bool Livre, List<Conflito> Conflitos);

    private const string Segunda = "2030-03-11";

    private async Task<(Semente.ClinicaSemeada c, HttpClient dono, long prof)> PreparaAsync(string marca, bool todosOsDias = false)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Slot", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        var dias = todosOsDias ? Enumerable.Range(0, 7) : [1];
        await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = dias.SelectMany(d => new[] { new { diaSemana = d, inicio = "08:00", fim = "10:00" }, new { diaSemana = d, inicio = "14:00", fim = "15:00" } })
        });
        return (c, dono, p.Id);
    }

    private static string[] Inicios(Dia d) => d.Horarios.Select(h => h.Inicio).ToArray();

    [Fact]
    public async Task OFERTA_USA_A_DURACAO_DO_TIPO_E_RESPEITA_BLOQUEIO_E_FERIADO()
    {
        var (_, dono, prof) = await PreparaAsync("Slots");

        var padrao = await dono.GetFromJsonAsync<Oferta>($"/api/profissionais/{prof}/horarios?de={Segunda}");
        Assert.Equal(30, padrao!.DuracaoMinutos);
        Assert.Equal(["08:00", "08:30", "09:00", "09:30", "14:00", "14:30"], Inicios(padrao.Dias[0]));

        var tipo = (await (await dono.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Primeira vez", duracaoMinutos = 45 }))
            .Content.ReadFromJsonAsync<Tipo>())!;
        var longa = await dono.GetFromJsonAsync<Oferta>($"/api/profissionais/{prof}/horarios?de={Segunda}&tipoConsultaId={tipo.Id}");
        Assert.Equal(["08:00", "08:45", "14:00"], Inicios(longa!.Dias[0]));

        await dono.PostAsJsonAsync("/api/bloqueios", new { profissionalId = prof, tipo = "outro", inicio = $"{Segunda}T08:30", fim = $"{Segunda}T09:30" });
        var bloqueada = await dono.GetFromJsonAsync<Oferta>($"/api/profissionais/{prof}/horarios?de={Segunda}");
        Assert.Equal(["08:00", "09:30", "14:00", "14:30"], Inicios(bloqueada!.Dias[0]));

        // Duas semanas: só as segundas têm horário; a de feriado, nenhum.
        await dono.PostAsJsonAsync("/api/feriados", new { data = "2030-03-18", nome = "Feriado local" });
        var semanas = await dono.GetFromJsonAsync<Oferta>($"/api/profissionais/{prof}/horarios?de={Segunda}&ate=2030-03-24");
        Assert.Equal(14, semanas!.Dias.Count);
        Assert.Single(semanas.Dias, d => d.Horarios.Count > 0);
        Assert.Empty(semanas.Dias.Single(d => d.Data == "2030-03-18").Horarios);

        Assert.Equal(HttpStatusCode.BadRequest, (await dono.GetAsync($"/api/profissionais/{prof}/horarios?de={Segunda}&ate=2030-05-01")).StatusCode);
    }

    [Fact]
    public async Task ANTECEDENCIA_DA_CLINICA_E_SO_DO_PORTAL_A_RECEPCAO_MARCA_NA_HORA()
    {
        var (_, dono, prof) = await PreparaAsync("Antecedencia", todosOsDias: true);
        var amanha = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(DateTime.UtcNow, "America/Fortaleza")).AddDays(1).ToString("yyyy-MM-dd");

        Assert.NotEmpty((await dono.GetFromJsonAsync<Oferta>($"/api/profissionais/{prof}/horarios?de={amanha}"))!.Dias[0].Horarios);

        var clinica = await dono.GetFromJsonAsync<Dictionary<string, object>>("/api/clinica");
        var alt = await dono.PutAsJsonAsync("/api/clinica", new
        {
            nome = clinica!["nome"].ToString(), fusoHorario = "America/Fortaleza", antecedenciaMinimaMinutos = 3 * 24 * 60
        });
        Assert.Equal(HttpStatusCode.OK, alt.StatusCode);

        // A recepção continua vendo e marcando o horário de amanhã: a antecedência vale só para a agenda online.
        var oferta = await dono.GetFromJsonAsync<Oferta>($"/api/profissionais/{prof}/horarios?de={amanha}");
        Assert.Equal(0, oferta!.AntecedenciaMinimaMinutos);
        Assert.NotEmpty(oferta.Dias[0].Horarios);

        var conf = await dono.GetFromJsonAsync<Conferencia>($"/api/profissionais/{prof}/conferir?inicio={amanha}T08:00");
        Assert.True(conf!.Livre);
        Assert.DoesNotContain(conf.Conflitos, x => x.Motivo == "antecedencia");

        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync("/api/clinica", new
        { nome = clinica["nome"].ToString(), fusoHorario = "America/Fortaleza", antecedenciaMinimaMinutos = -5 })).StatusCode);
    }

    [Fact]
    public async Task CONFERIR_DIZ_POR_QUE_O_HORARIO_NAO_CABE()
    {
        var (_, dono, prof) = await PreparaAsync("Conferir");
        var livre = await dono.GetFromJsonAsync<Conferencia>($"/api/profissionais/{prof}/conferir?inicio={Segunda}T08:00");
        Assert.True(livre!.Livre);

        var almoco = await dono.GetFromJsonAsync<Conferencia>($"/api/profissionais/{prof}/conferir?inicio={Segunda}T12:00");
        Assert.Equal(["fora_da_grade"], almoco!.Conflitos.Select(c => c.Motivo));

        // Termina depois do turno: também fora da grade.
        Assert.False((await dono.GetFromJsonAsync<Conferencia>($"/api/profissionais/{prof}/conferir?inicio={Segunda}T09:45"))!.Livre);

        await dono.PostAsJsonAsync("/api/bloqueios", new { tipo = "sala", inicio = $"{Segunda}T08:00", fim = $"{Segunda}T09:00" });
        var bloq = await dono.GetFromJsonAsync<Conferencia>($"/api/profissionais/{prof}/conferir?inicio={Segunda}T08:00");
        Assert.Equal(["bloqueado"], bloq!.Conflitos.Select(c => c.Motivo));

        var passado = await dono.GetFromJsonAsync<Conferencia>($"/api/profissionais/{prof}/conferir?inicio=2020-03-02T08:00");
        Assert.Contains(passado!.Conflitos, c => c.Motivo == "passado");
    }

    [Fact]
    public async Task MEDICO_VE_HORARIOS_DESATIVADO_NAO_RECEBE_E_OUTRA_CLINICA_E_404()
    {
        var (c, dono, prof) = await PreparaAsync("SlotsIso");
        var medico = await api.ComoAsync(c.Medico.Email);
        Assert.Equal(HttpStatusCode.OK, (await medico.GetAsync($"/api/profissionais/{prof}/horarios?de={Segunda}")).StatusCode);

        var outra = await Semente.ClinicaAsync("SlotsIsoB");
        var donoB = await api.ComoAsync(outra.Dono.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/profissionais/{prof}/horarios?de={Segunda}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/profissionais/{prof}/conferir?inicio={Segunda}T08:00")).StatusCode);

        // Tipo de outra clínica: 404, igual a inexistente.
        var tipoB = (await (await donoB.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Retorno", duracaoMinutos = 20 }))
            .Content.ReadFromJsonAsync<Tipo>())!;
        Assert.Equal(HttpStatusCode.NotFound, (await dono.GetAsync($"/api/profissionais/{prof}/horarios?de={Segunda}&tipoConsultaId={tipoB.Id}")).StatusCode);

        await dono.PutAsJsonAsync($"/api/profissionais/{prof}", new { nome = "Dr. Slot", duracaoPadraoMinutos = 30, cor = "#2563eb", ativo = false });
        Assert.Equal(HttpStatusCode.Conflict, (await dono.GetAsync($"/api/profissionais/{prof}/horarios?de={Segunda}")).StatusCode);
    }
}
