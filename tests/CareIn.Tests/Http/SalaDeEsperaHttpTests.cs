using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 4, BLOCO 1: CHECK-IN E SALA DE ESPERA =====================
///
/// Chegou → aguardando (só no dia), chamar → em atendimento, encerrar → atendida. A sala mostra a
/// chegar (com atraso), na sala (com espera) e em atendimento, e quem chegou segue segurando o horário.
///
/// Os testes rodam "hoje" de verdade: a clínica recebe um fuso fixo (Etc/GMT±N) em que agora é por volta
/// do meio-dia, para que 13:00 seja sempre futuro e o dia não vire no meio do teste.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class SalaDeEsperaHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Pac(long Id);
    private sealed record Consulta(long Id, string Inicio, string Estado);
    private sealed record Item(long ConsultaId, string Inicio, string Paciente, string Profissional, string Estado, string? ChegouEm,
        string? ChamadoEm, int? AtrasoMinutos, int? EsperaMinutos, bool PodeCheckIn, bool PodeDesfazerCheckIn, bool PodeChamar, bool PodeFinalizar);
    private sealed record Sala(string Data, string Agora, List<Item> AChegar, List<Item> NaSala, List<Item> EmAtendimento,
        int Atendidas, int Faltas);
    private sealed record Recusa(string Erro);

    private sealed record Cenario(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof, string Hoje, string Amanha);

    /// <summary>Fuso fixo em que agora é ~12h. Etc/GMT tem o sinal invertido: Etc/GMT-3 = UTC+3.</summary>
    private static string FusoDoMeioDia()
    {
        var deslocamento = 12 - DateTime.UtcNow.Hour;
        return deslocamento == 0 ? "Etc/GMT" : $"Etc/GMT{(deslocamento > 0 ? "-" : "+")}{Math.Abs(deslocamento)}";
    }

    private async Task<Cenario> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var fuso = FusoDoMeioDia();
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = $"Clínica {marca}", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "06:00", fim = "20:00" })
        })).EnsureSuccessStatusCode();
        var hoje = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(fuso)));
        return new Cenario(c, dono, p.Id, hoje.ToString("yyyy-MM-dd"), hoje.AddDays(1).ToString("yyyy-MM-dd"));
    }

    private static async Task<long> MarcarAsync(Cenario c, string nome, string inicio, long? prof = null)
    {
        var pac = (await (await c.Dono.PostAsJsonAsync("/api/pacientes", new { nome })).Content.ReadFromJsonAsync<Pac>())!;
        var r = await c.Dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof ?? c.Prof, pacienteId = pac.Id, inicio });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Consulta>())!.Id;
    }

    private static async Task<T> Ler<T>(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.Equal(esperado, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task CHECK_IN_CHAMAR_E_ENCERRAR_MOVEM_O_PACIENTE_PELA_SALA()
    {
        var c = await PreparaAsync("SalaFluxo");
        var id = await MarcarAsync(c, "Ana Chega", $"{c.Hoje}T13:00");

        // Um lembrete que ainda ia sair perde o sentido quando o paciente chega.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            db.Lembretes.Add(new Lembrete
            {
                ClinicaId = c.Clinica.Id, ConsultaId = id, Tipo = TipoLembrete.H2, AgendadoPara = DateTime.UtcNow.AddMinutes(30),
                ProximaTentativaEm = DateTime.UtcNow.AddMinutes(30), CriadoEm = DateTime.UtcNow, AtualizadoEm = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Equal(c.Hoje, sala.Data);
        var aChegar = Assert.Single(sala.AChegar);
        Assert.True(aChegar.PodeCheckIn);
        Assert.False(aChegar.PodeChamar);
        Assert.Null(aChegar.AtrasoMinutos);

        var chegou = await Ler<Consulta>(await c.Dono.PostAsync($"/api/consultas/{id}/check-in", null));
        Assert.Equal("aguardando", chegou.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).StatusCode);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
            Assert.Equal(EstadoLembrete.Descartado, (await db.Lembretes.SingleAsync(l => l.ConsultaId == id)).Estado);

        sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Empty(sala.AChegar);
        var naSala = Assert.Single(sala.NaSala);
        Assert.Equal(0, naSala.EsperaMinutos);
        Assert.NotNull(naSala.ChegouEm);
        Assert.True(naSala.PodeChamar);
        Assert.True(naSala.PodeDesfazerCheckIn);

        var chamado = await Ler<Consulta>(await c.Dono.PostAsync($"/api/consultas/{id}/chamar", null));
        Assert.Equal("em_atendimento", chamado.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsync($"/api/consultas/{id}/chamar", null)).StatusCode);
        sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Empty(sala.NaSala);
        Assert.NotNull(Assert.Single(sala.EmAtendimento).ChamadoEm);

        // Encerrar antes do horário marcado vale: o paciente chegou e foi atendido.
        var fim = await Ler<Consulta>(await c.Dono.PostAsync($"/api/consultas/{id}/finalizar", null));
        Assert.Equal("atendida", fim.Estado);
        sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Empty(sala.EmAtendimento);
        Assert.Equal(1, sala.Atendidas);

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            var para = await db.ConsultasEventos.Where(e => e.ConsultaId == id).OrderBy(e => e.Id).Select(e => e.Para).ToListAsync();
            Assert.Equal([EstadoConsulta.Agendada, EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento, EstadoConsulta.Atendida], para);
            var acoes = await db.EventosAcesso.IgnoreQueryFilters().Where(e => e.ClinicaId == c.Clinica.Id && e.Alvo == $"consulta:{id}")
                .Select(e => e.Acao).ToListAsync();
            Assert.Contains(AcoesTrilha.CheckIn, acoes);
            Assert.Contains(AcoesTrilha.PacienteChamado, acoes);
            Assert.Contains(AcoesTrilha.AtendimentoFinalizado, acoes);
        }
    }

    [Fact]
    public async Task CHECK_IN_SO_NO_DIA_E_SO_PELOS_GESTOS_PROPRIOS()
    {
        var c = await PreparaAsync("SalaDia");
        var amanha = await MarcarAsync(c, "Beto Amanhã", $"{c.Amanha}T09:00");
        var r = await c.Dono.PostAsync($"/api/consultas/{amanha}/check-in", null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("dia da consulta", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        var hoje = await MarcarAsync(c, "Cris Hoje", $"{c.Hoje}T14:00");
        // A troca de estado comum não leva à sala nem ao atendimento.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Dono.PostAsJsonAsync($"/api/consultas/{hoje}/estado", new { estado = "aguardando" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Dono.PostAsJsonAsync($"/api/consultas/{hoje}/estado", new { estado = "em_atendimento" })).StatusCode);
        // Chamar quem não chegou, não.
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsync($"/api/consultas/{hoje}/chamar", null)).StatusCode);

        (await c.Dono.PostAsync($"/api/consultas/{hoje}/check-in", null)).EnsureSuccessStatusCode();
        // Quem chegou não "falta" nem volta a confirmada pela troca comum.
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsJsonAsync($"/api/consultas/{hoje}/estado", new { estado = "faltou" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsJsonAsync($"/api/consultas/{hoje}/estado", new { estado = "confirmada" })).StatusCode);

        var cancelada = await MarcarAsync(c, "Davi Cancela", $"{c.Hoje}T15:00");
        (await c.Dono.PostAsJsonAsync($"/api/consultas/{cancelada}/estado", new { estado = "cancelada" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsync($"/api/consultas/{cancelada}/check-in", null)).StatusCode);
    }

    [Fact]
    public async Task DESFAZER_A_CHEGADA_VOLTA_AO_ESTADO_DE_ANTES_ATE_SER_CHAMADO()
    {
        var c = await PreparaAsync("SalaDesfaz");
        var id = await MarcarAsync(c, "Eva Engano", $"{c.Hoje}T13:30");
        (await c.Dono.PostAsJsonAsync($"/api/consultas/{id}/estado", new { estado = "confirmada" })).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();

        var volta = await Ler<Consulta>(await c.Dono.DeleteAsync($"/api/consultas/{id}/check-in"));
        Assert.Equal("confirmada", volta.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.DeleteAsync($"/api/consultas/{id}/check-in")).StatusCode);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
            Assert.Null((await db.Consultas.SingleAsync(x => x.Id == id)).ChegouEm);

        (await c.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{id}/chamar", null)).EnsureSuccessStatusCode();
        var r = await c.Dono.DeleteAsync($"/api/consultas/{id}/check-in");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("já foi chamado", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);
    }

    [Fact]
    public async Task O_MEDICO_CHAMA_E_ENCERRA_OS_SEUS_MAS_NAO_FAZ_CHECK_IN_NEM_CHAMA_OS_DOS_OUTROS()
    {
        var c = await PreparaAsync("SalaMedico");
        var outro = (await (await c.Dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Outro", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await c.Dono.PutAsJsonAsync($"/api/profissionais/{outro.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "06:00", fim = "20:00" })
        })).EnsureSuccessStatusCode();
        (await c.Dono.PutAsJsonAsync($"/api/profissionais/{c.Prof}",
            new { nome = "Dra. Lia", duracaoPadraoMinutos = 30, cor = "#2563eb", ativo = true, usuarioId = c.Clinica.Medico.Id })).EnsureSuccessStatusCode();

        var minha = await MarcarAsync(c, "Fábio Meu", $"{c.Hoje}T13:00");
        var dele = await MarcarAsync(c, "Gil Dele", $"{c.Hoje}T13:00", outro.Id);
        var medico = await api.ComoAsync(c.Clinica.Medico.Email);

        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PostAsync($"/api/consultas/{minha}/check-in", null)).StatusCode);
        (await c.Dono.PostAsync($"/api/consultas/{minha}/check-in", null)).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{dele}/check-in", null)).EnsureSuccessStatusCode();

        var sala = (await medico.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Equal(2, sala.NaSala.Count);
        Assert.True(sala.NaSala.Single(i => i.ConsultaId == minha).PodeChamar);
        Assert.False(sala.NaSala.Single(i => i.ConsultaId == dele).PodeChamar);
        Assert.All(sala.NaSala, i => Assert.False(i.PodeCheckIn || i.PodeDesfazerCheckIn));

        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PostAsync($"/api/consultas/{dele}/chamar", null)).StatusCode);
        Assert.Equal("em_atendimento", (await Ler<Consulta>(await medico.PostAsync($"/api/consultas/{minha}/chamar", null))).Estado);
        Assert.Equal("atendida", (await Ler<Consulta>(await medico.PostAsync($"/api/consultas/{minha}/finalizar", null))).Estado);

        // Filtro por profissional.
        var soDele = (await c.Dono.GetFromJsonAsync<Sala>($"/api/sala-de-espera?profissionalId={outro.Id}"))!;
        Assert.Equal(dele, Assert.Single(soDele.NaSala).ConsultaId);
        Assert.Equal(0, soDele.Atendidas);
    }

    [Fact]
    public async Task ATRASO_DE_QUEM_NAO_CHEGOU_E_HORARIO_SEGURADO_POR_QUEM_CHEGOU()
    {
        var c = await PreparaAsync("SalaAtraso");
        var atrasado = await MarcarAsync(c, "Hugo Atrasa", $"{c.Hoje}T16:00");
        // O horário "passa": a consulta vai para 20 minutos atrás.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            var inicio = DateTime.UtcNow.AddMinutes(-20);
            await db.Consultas.Where(x => x.Id == atrasado)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Inicio, inicio).SetProperty(x => x.Fim, inicio.AddMinutes(30)));
        }
        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.InRange(Assert.Single(sala.AChegar).AtrasoMinutos!.Value, 19, 21);

        // Quem chegou segue ocupando o horário: marcar por cima dá conflito.
        var id = await MarcarAsync(c, "Iris Chegou", $"{c.Hoje}T17:00");
        (await c.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
        var pac = (await (await c.Dono.PostAsJsonAsync("/api/pacientes", new { nome = "João Por Cima" })).Content.ReadFromJsonAsync<Pac>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = c.Prof, pacienteId = pac.Id, inicio = $"{c.Hoje}T17:00" })).StatusCode);
    }

    [Fact]
    public async Task CONSULTA_DE_OUTRA_CLINICA_E_404()
    {
        var a = await PreparaAsync("SalaA");
        var b = await PreparaAsync("SalaB");
        var deB = await MarcarAsync(b, "Lia De B", $"{b.Hoje}T13:00");
        Assert.Equal(HttpStatusCode.NotFound, (await a.Dono.PostAsync($"/api/consultas/{deB}/check-in", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Dono.PostAsync($"/api/consultas/{deB}/chamar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Dono.DeleteAsync($"/api/consultas/{deB}/check-in")).StatusCode);
        Assert.Empty((await a.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!.AChegar);
    }
}
