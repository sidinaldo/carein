using System.Net;
using System.Net.Http.Json;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>Fase 3, bloco 1: o portal público. Sem login, a clínica vem do slug. Os critérios: só
/// horário realmente livre; portal e recepção no mesmo horário, UM agendamento; nada de paciente nem
/// de outra clínica exposto; telefone reconhecido sem duplicar; liga/desliga e aprovação da recepção.</summary>
[Collection("banco")]
public sealed class PortalHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record EspecialidadeP(long Id, string Nome);
    private sealed record ProfissionalP(long Id, string Nome, List<long> EspecialidadeIds);
    private sealed record PortalP(string Nome, string Hoje, string Ate, bool ExigeAprovacao, List<EspecialidadeP> Especialidades,
        List<ProfissionalP> Profissionais);
    private sealed record HorarioP(long ProfissionalId, string Inicio);
    private sealed record DiaP(string Data, List<HorarioP> Horarios);
    private sealed record HorariosP(List<DiaP> Dias);
    private sealed record Consulta(long Id, long PacienteId, string Estado, string Canal, string Inicio);

    /// <summary>Uma semana à frente, na hora da clínica (Natal, UTC-3): dentro da janela do portal.</summary>
    private static readonly string Dia = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(7).ToString("yyyy-MM-dd");

    private async Task<(Semente.ClinicaSemeada c, HttpClient dono, long prof)> PreparaAsync(string marca, bool aprovacao = false,
        bool ligar = true)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = $"Dra. {marca}", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "12:00" })
        })).EnsureSuccessStatusCode();
        if (ligar)
            (await dono.PutAsJsonAsync("/api/clinica", new
            {
                nome = $"Clínica {marca}", fusoHorario = "America/Fortaleza", portalAtivo = true, portalExigeAprovacao = aprovacao
            })).EnsureSuccessStatusCode();
        return (c, dono, p.Id);
    }

    private static object Pedido(long prof, string hora, string nome = "Joana Portal", string whatsapp = "(84) 99777-1111") =>
        new { profissionalId = prof, inicio = $"{Dia}T{hora}", nome, whatsapp };

    private static async Task<T> Ler<T>(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<int> ContarAsync(string sql)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        return await db.Database.SqlQueryRaw<int>(sql).SingleAsync();
    }

    private async Task<List<HorarioP>> HorariosAsync(string slug, long? prof = null)
    {
        var h = await Ler<HorariosP>(await api.CreateClient().GetAsync(
            $"/api/portal/{slug}/horarios?de={Dia}" + (prof is { } p ? $"&profissionalId={p}" : "")));
        return h.Dias.SingleOrDefault(d => d.Data == Dia)?.Horarios ?? [];
    }

    // ============================================================ o critério da disputa
    [Fact]
    public async Task PORTAL_E_RECEPCAO_NO_MESMO_HORARIO_DAO_UM_AGENDAMENTO_SO()
    {
        var (c, dono, prof) = await PreparaAsync("Disputa");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        var anonimo = api.CreateClient();

        using var largada = new ManualResetEventSlim();
        var pedidos = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            largada.Wait();
            return i % 2 == 0
                ? await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", Pedido(prof, "09:00", $"Paciente Portal {i}",
                    $"(84) 9{i:D4}-1234"))
                : await recepcao.PostAsJsonAsync("/api/consultas", new
                {
                    profissionalId = prof, paciente = new { nome = $"Paciente Balcao {i}", telefone = $"(84) 9{i:D4}-5678" },
                    inicio = $"{Dia}T09:00"
                });
        })).ToList();
        largada.Set();
        var respostas = await Task.WhenAll(pedidos);

        Assert.Single(respostas, r => r.IsSuccessStatusCode);
        Assert.Equal(19, respostas.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM consultas WHERE profissional_id = {prof} AND estado <> 'cancelada'"));
        Assert.DoesNotContain(await HorariosAsync(c.Slug), h => h.Inicio == "09:00");
    }

    // ============================================================ marcar
    [Fact]
    public async Task MARCA_PELO_PORTAL_RECONHECE_O_TELEFONE_E_A_AGENDA_VE()
    {
        var (c, dono, prof) = await PreparaAsync("Marca");
        var anonimo = api.CreateClient();

        var portal = await Ler<PortalP>(await anonimo.GetAsync($"/api/portal/{c.Slug}"));
        Assert.Equal("Clínica Marca", portal.Nome);
        Assert.Single(portal.Profissionais, p => p.Id == prof);
        Assert.False(portal.ExigeAprovacao);
        Assert.Contains(await HorariosAsync(c.Slug), h => h.Inicio == "08:00" && h.ProfissionalId == prof);

        var r1 = await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", Pedido(prof, "08:00"));
        var corpo1 = await r1.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Contains("\"hora\":\"08:00\"", corpo1);
        Assert.Contains("\"aguardaAprovacao\":false", corpo1);
        // Nada de paciente na resposta pública.
        Assert.DoesNotContain("paciente", corpo1, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("99777", corpo1);

        // Mesmo nome e mesmo telefone (escrito de outro jeito): o mesmo paciente, resposta igual.
        var r2 = await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar",
            Pedido(prof, "08:30", "  joana   portal ", "84997771111"));
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        Assert.Equal(corpo1.Replace("08:00", "08:30"), await r2.Content.ReadAsStringAsync());
        // Mesmo telefone, outro nome (a mãe marcando pelo filho): outro paciente.
        Assert.Equal(HttpStatusCode.OK,
            (await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", Pedido(prof, "09:00", "Pedro Portal"))).StatusCode);
        Assert.Equal(2, await ContarAsync($"SELECT count(*)::int AS \"Value\" FROM pacientes WHERE clinica_id = {c.Id}"));

        // A recepção vê, com o canal; e o horário saiu da oferta.
        var agenda = await dono.GetFromJsonAsync<List<Consulta>>($"/api/consultas?de={Dia}");
        Assert.Equal(3, agenda!.Count);
        Assert.All(agenda, x => { Assert.Equal("portal", x.Canal); Assert.Equal("agendada", x.Estado); });
        Assert.Equal(1, agenda.Select(x => x.PacienteId).Distinct().Count(id => agenda.Count(a => a.PacienteId == id) == 2));
        Assert.DoesNotContain(await HorariosAsync(c.Slug), h => h.Inicio is "08:00" or "08:30" or "09:00");
        // Na trilha, sem usuário: foi o paciente.
        Assert.Equal(3, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM eventos_acesso WHERE clinica_id = {c.Id} AND acao = 'consulta_marcada_portal' AND usuario_id IS NULL"));
    }

    [Fact]
    public async Task SO_O_HORARIO_OFERECIDO_E_ACEITO()
    {
        var (c, _, prof) = await PreparaAsync("Oferecido");
        var anonimo = api.CreateClient();
        async Task<HttpStatusCode> Marcar(object pedido) =>
            (await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", pedido)).StatusCode;

        Assert.Equal(HttpStatusCode.Conflict, await Marcar(Pedido(prof, "09:07")));   // livre, mas não é horário da agenda
        Assert.Equal(HttpStatusCode.Conflict, await Marcar(Pedido(prof, "13:00")));   // fora da grade
        var ontem = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(-1).ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.Conflict, await Marcar(new
        {
            profissionalId = prof, inicio = $"{ontem}T09:00", nome = "Joana Portal", whatsapp = "(84) 99777-1111"
        }));
        var longe = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(60).ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.Conflict, await Marcar(new
        {
            profissionalId = prof, inicio = $"{longe}T09:00", nome = "Joana Portal", whatsapp = "(84) 99777-1111"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, await Marcar(Pedido(prof, "09:00", whatsapp: "123")));
        Assert.Equal(HttpStatusCode.BadRequest, await Marcar(Pedido(prof, "09:00", nome: " ")));
        Assert.Equal(0, await ContarAsync($"SELECT count(*)::int AS \"Value\" FROM consultas WHERE clinica_id = {c.Id}"));
        Assert.Equal(0, await ContarAsync($"SELECT count(*)::int AS \"Value\" FROM pacientes WHERE clinica_id = {c.Id}"));

        // Horários: nada do passado, nada além da janela (lista vazia, não erro).
        var h = await Ler<HorariosP>(await anonimo.GetAsync($"/api/portal/{c.Slug}/horarios?de={longe}"));
        Assert.Empty(h.Dias);
    }

    [Fact]
    public async Task UM_WHATSAPP_NAO_SEGURA_A_AGENDA_INTEIRA()
    {
        var (c, _, prof) = await PreparaAsync("Abuso");
        var anonimo = api.CreateClient();
        string[] horas = ["08:00", "08:30", "09:00", "09:30"];
        var status = new List<HttpStatusCode>();
        for (var i = 0; i < horas.Length; i++)
            status.Add((await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", Pedido(prof, horas[i], $"Filho Numero {i}"))).StatusCode);
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Conflict], status);
    }

    // ============================================================ aprovação da recepção
    [Fact]
    public async Task COM_APROVACAO_O_PEDIDO_SEGURA_O_HORARIO_ATE_A_RECEPCAO_DECIDIR()
    {
        var (c, _, prof) = await PreparaAsync("Aprova", aprovacao: true);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        var anonimo = api.CreateClient();

        var r = await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", Pedido(prof, "10:00"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("\"aguardaAprovacao\":true", await r.Content.ReadAsStringAsync());
        var agenda = await recepcao.GetFromJsonAsync<List<Consulta>>($"/api/consultas?de={Dia}");
        var pedido = Assert.Single(agenda!);
        Assert.Equal("solicitada", pedido.Estado);

        // Segura: nem o portal nem a recepção marcam por cima.
        Assert.DoesNotContain(await HorariosAsync(c.Slug), h => h.Inicio == "10:00");
        Assert.Equal(HttpStatusCode.Conflict, (await recepcao.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = prof, paciente = new { nome = "Balcao Teste", telefone = "(84) 98111-2222" }, inicio = $"{Dia}T10:00"
        })).StatusCode);
        // Pedido não se confirma nem remarca antes de aprovado.
        Assert.Equal(HttpStatusCode.Conflict,
            (await recepcao.PostAsJsonAsync($"/api/consultas/{pedido.Id}/estado", new { estado = "confirmada" })).StatusCode);

        // Aprovar: vira agendada.
        var aprovada = await Ler<Consulta>(await recepcao.PostAsJsonAsync($"/api/consultas/{pedido.Id}/estado", new { estado = "agendada" }));
        Assert.Equal("agendada", aprovada.Estado);
        // Agendada não "volta" a agendada.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await recepcao.PostAsJsonAsync($"/api/consultas/{pedido.Id}/estado", new { estado = "agendada" })).StatusCode);

        // Recusar outro pedido: cancelada, e o horário volta a ser oferecido.
        Assert.Equal(HttpStatusCode.OK,
            (await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar", Pedido(prof, "11:00", "Outra Pessoa", "(84) 98222-3333"))).StatusCode);
        var outro = (await recepcao.GetFromJsonAsync<List<Consulta>>($"/api/consultas?de={Dia}"))!.Single(x => x.Estado == "solicitada");
        Assert.Equal("cancelada", (await Ler<Consulta>(await recepcao.PostAsJsonAsync($"/api/consultas/{outro.Id}/estado",
            new { estado = "cancelada", motivo = "sem vaga para esse procedimento" }))).Estado);
        Assert.Contains(await HorariosAsync(c.Slug), h => h.Inicio == "11:00");
        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM eventos_acesso WHERE clinica_id = {c.Id} AND acao = 'pedido_portal_aprovado'"));
        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM eventos_acesso WHERE clinica_id = {c.Id} AND acao = 'pedido_portal_recusado'"));
    }

    // ============================================================ isolamento e exposição
    [Fact]
    public async Task DESLIGADO_INEXISTENTE_OU_DE_OUTRA_CLINICA_E_O_MESMO_404()
    {
        var (a, _, profA) = await PreparaAsync("PortalA");
        var (b, donoB, profB) = await PreparaAsync("PortalB");
        var (desligada, _, profD) = await PreparaAsync("PortalOff", ligar: false);
        var anonimo = api.CreateClient();

        var naoTem = await anonimo.GetAsync("/api/portal/nao-existe-esta");
        var off = await anonimo.GetAsync($"/api/portal/{desligada.Slug}");
        Assert.Equal(HttpStatusCode.NotFound, naoTem.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
        Assert.Equal(await naoTem.Content.ReadAsStringAsync(), await off.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound,
            (await anonimo.PostAsJsonAsync($"/api/portal/{desligada.Slug}/marcar", Pedido(profD, "09:00"))).StatusCode);

        // O slug de A nunca mostra nem marca o profissional de B.
        var portalA = await Ler<PortalP>(await anonimo.GetAsync($"/api/portal/{a.Slug}"));
        Assert.Equal([profA], portalA.Profissionais.Select(p => p.Id).ToList());
        Assert.DoesNotContain(await HorariosAsync(a.Slug), h => h.ProfissionalId == profB);
        Assert.Equal(HttpStatusCode.NotFound,
            (await anonimo.GetAsync($"/api/portal/{a.Slug}/horarios?de={Dia}&profissionalId={profB}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await anonimo.PostAsJsonAsync($"/api/portal/{a.Slug}/marcar", Pedido(profB, "09:00"))).StatusCode);

        // Logado como dono de B abrindo o portal de A: o token é ignorado, vale o slug.
        var comoB = await Ler<PortalP>(await donoB.GetAsync($"/api/portal/{a.Slug}"));
        Assert.Equal([profA], comoB.Profissionais.Select(p => p.Id).ToList());
        Assert.Equal(HttpStatusCode.OK, (await donoB.PostAsJsonAsync($"/api/portal/{a.Slug}/marcar", Pedido(profA, "09:00"))).StatusCode);
        Assert.Equal(1, await ContarAsync($"SELECT count(*)::int AS \"Value\" FROM consultas WHERE clinica_id = {a.Id}"));
        Assert.Equal(0, await ContarAsync($"SELECT count(*)::int AS \"Value\" FROM consultas WHERE clinica_id = {b.Id}"));
        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM consultas WHERE clinica_id = {a.Id} AND criado_por IS NULL"));
    }

    [Fact]
    public async Task ESPECIALIDADE_FILTRA_E_PRIMEIRO_DISPONIVEL_JUNTA_OS_PROFISSIONAIS()
    {
        var (c, dono, prof1) = await PreparaAsync("Espec");
        var prof2 = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Segundo", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!.Id;
        (await dono.PutAsJsonAsync($"/api/profissionais/{prof2}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "10:00", fim = "11:00" })
        })).EnsureSuccessStatusCode();
        var esp = (await (await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Cardiologia" }))
            .Content.ReadFromJsonAsync<Prof>())!.Id;
        (await dono.PutAsJsonAsync($"/api/profissionais/{prof2}", new
        {
            nome = "Dr. Segundo", duracaoPadraoMinutos = 30, cor = "#2563eb", especialidadeIds = new[] { esp }, ativo = true
        })).EnsureSuccessStatusCode();

        var portal = await Ler<PortalP>(await api.CreateClient().GetAsync($"/api/portal/{c.Slug}"));
        Assert.Equal(["Cardiologia"], portal.Especialidades.Select(e => e.Nome).ToList());
        Assert.Equal([esp], portal.Profissionais.Single(p => p.Id == prof2).EspecialidadeIds);

        var todos = await HorariosAsync(c.Slug);
        Assert.Contains(todos, h => h.ProfissionalId == prof1);
        Assert.Contains(todos, h => h.ProfissionalId == prof2 && h.Inicio == "10:00");
        var cardio = await Ler<HorariosP>(await api.CreateClient().GetAsync($"/api/portal/{c.Slug}/horarios?de={Dia}&especialidadeId={esp}"));
        Assert.All(cardio.Dias.SelectMany(d => d.Horarios), h => Assert.Equal(prof2, h.ProfissionalId));
    }
}

public sealed class ApiComLimiteDoPortal() : ApiDeTeste(new() { ["RateLimit:PortalMarcarPorHora"] = "2" });

/// <summary>Marcar pelo portal tem balde próprio e apertado, por IP; ler não come esse balde.</summary>
[Collection("banco")]
public sealed class RateLimitPortalHttpTests(ApiComLimiteDoPortal api) : IClassFixture<ApiComLimiteDoPortal>
{
    [Fact]
    public async Task A_TERCEIRA_MARCACAO_NA_HORA_E_429_E_LER_CONTINUA()
    {
        var c = await Semente.ClinicaAsync("LimitePortal");
        var anonimo = api.CreateClient();
        // Slug que não existe: o balde conta a tentativa do mesmo jeito.
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar",
                new { profissionalId = 1, inicio = "2030-01-01T09:00", nome = "Teste Limite", whatsapp = "(84) 99999-0000" })).StatusCode);
        var r = await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar",
            new { profissionalId = 1, inicio = "2030-01-01T09:00", nome = "Teste Limite", whatsapp = "(84) 99999-0000" });
        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync($"/api/portal/{c.Slug}")).StatusCode);
    }
}
