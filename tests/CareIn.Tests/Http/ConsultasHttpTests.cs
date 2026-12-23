using System.Net;
using System.Net.Http.Json;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Tests.Http;

/// <summary>Fase 2, bloco 5: a reserva. O critério do Muse é o primeiro teste — dois (ou vinte) cliques
/// no mesmo horário, UM agendamento só. Depois: estados, remarcar ligado, encaixe na trilha, bloqueio
/// que só avisa, isolamento e o banco recusando o que a API nem deixaria passar.</summary>
[Collection("banco")]
public sealed class ConsultasHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Conflito(string Motivo, string Descricao);
    private sealed record Recusa(string Erro, List<Conflito>? Conflitos);
    private sealed record Consulta(long Id, long ProfissionalId, long PacienteId, string PacienteNome, string? PacienteTelefone,
        string Inicio, string Fim, string Estado, bool Encaixe, long? OrigemId, long? RemarcadaParaId, long? RetornoDeId, string? RetornoAte, string? OrigemInicio = null);
    private sealed record Evento(string? De, string Para, string? Motivo, string? UsuarioNome);
    private sealed record Detalhe(Consulta Consulta, List<Evento> Historico);
    private sealed record Afetada(long Id, string PacienteNome, string Inicio, string Motivo);
    private sealed record Bloqueio(long Id, List<Afetada>? ConsultasAfetadas);
    private sealed record Horario(string Inicio, string Fim);
    private sealed record Dia(string Data, List<Horario> Horarios);
    private sealed record Oferta(List<Dia> Dias);

    private const string Segunda = "2030-03-11";

    private async Task<(Semente.ClinicaSemeada c, HttpClient dono, long prof, long paciente)> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Reserva", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "12:00" })
        });
        var primeira = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = p.Id, paciente = new { nome = "Ana Paciente", telefone = "(84) 98888-7777" }, inicio = $"{Segunda}T11:30"
        }), HttpStatusCode.Created);
        return (c, dono, p.Id, primeira.PacienteId);
    }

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

    // ============================================================ o critério
    [Fact]
    public async Task VINTE_CLIQUES_NO_MESMO_HORARIO_DAO_UM_AGENDAMENTO_SO()
    {
        var (c, dono, prof, paciente) = await PreparaAsync("Duplo");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        // Recepção e dono, ao mesmo tempo, vinte vezes, no mesmo horário.
        using var largada = new ManualResetEventSlim();
        var pedidos = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            largada.Wait();
            return await (i % 2 == 0 ? dono : recepcao).PostAsJsonAsync("/api/consultas",
                new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:00" });
        })).ToList();
        largada.Set();
        var respostas = await Task.WhenAll(pedidos);

        Assert.Single(respostas, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(19, respostas.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        foreach (var r in respostas.Where(r => r.StatusCode == HttpStatusCode.Conflict))
            Assert.Contains((await r.Content.ReadFromJsonAsync<Recusa>())!.Conflitos!, x => x.Motivo == "ocupado");

        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM consultas WHERE profissional_id = {prof} AND inicio = '2030-03-11 12:00:00+00'"));

        // E o horário some da oferta.
        var oferta = await dono.GetFromJsonAsync<Oferta>($"/api/profissionais/{prof}/horarios?de={Segunda}");
        Assert.DoesNotContain(oferta!.Dias[0].Horarios, h => h.Inicio == "09:00");
        Assert.Contains(oferta.Dias[0].Horarios, h => h.Inicio == "09:30");
    }

    [Fact]
    public async Task DEZ_CLIQUES_EM_FORCAR_ENCAIXE_DAO_UM_ENCAIXE_SO()
    {
        var (c, dono, prof, paciente) = await PreparaAsync("EncaixeDuplo");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        // Horário já ocupado por outro paciente: só entra por encaixe.
        var outro = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = prof, paciente = new { nome = "Bruno Outro" }, inicio = $"{Segunda}T09:00"
        }), HttpStatusCode.Created);
        Assert.NotEqual(paciente, outro.PacienteId);

        using var largada = new ManualResetEventSlim();
        var pedidos = Enumerable.Range(0, 10).Select(i => Task.Run(async () =>
        {
            largada.Wait();
            return await (i % 2 == 0 ? dono : recepcao).PostAsJsonAsync("/api/consultas",
                new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:00", forcarEncaixe = true });
        })).ToList();
        largada.Set();
        var respostas = await Task.WhenAll(pedidos);

        Assert.Single(respostas, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(9, respostas.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM consultas WHERE profissional_id = {prof} AND encaixe AND paciente_id = {paciente}"));
        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM eventos_acesso WHERE acao = 'encaixe_forcado' AND clinica_id = {c.Id}"));
    }

    [Fact]
    public async Task HORARIOS_QUE_SE_CRUZAM_TAMBEM_NAO_PASSAM_E_O_BANCO_RECUSA_SOZINHO()
    {
        var (c, dono, prof, paciente) = await PreparaAsync("Cruza");
        await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:00" }), HttpStatusCode.Created);

        var meio = await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:15" });
        Assert.Equal(HttpStatusCode.Conflict, meio.StatusCode);
        // Encostado não é cruzado: 09:30 cabe.
        await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:30" }), HttpStatusCode.Created);

        // Escrevendo direto no banco, por fora da API: a exclusion constraint recusa.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO consultas (clinica_id, profissional_id, paciente_id, inicio, fim, estado, encaixe, criado_em, atualizado_em)
             VALUES ({c.Id}, {prof}, {paciente}, '2030-03-11 12:10:00+00', '2030-03-11 12:40:00+00', 'agendada', false, now(), now())
             """));
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, ex.SqlState);
    }

    // ============================================================ estados
    [Fact]
    public async Task ESTADOS_SEGUEM_A_MAQUINA_E_CANCELAR_LIBERA_O_HORARIO()
    {
        var (_, dono, prof, paciente) = await PreparaAsync("Estados");
        var c1 = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T08:00" }), HttpStatusCode.Created);
        Assert.Equal("agendada", c1.Estado);

        var conf = await Ler<Consulta>(await dono.PostAsJsonAsync($"/api/consultas/{c1.Id}/estado", new { estado = "confirmada" }));
        Assert.Equal("confirmada", conf.Estado);

        // Atendida no futuro, não; remarcada por esta rota, não.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync($"/api/consultas/{c1.Id}/estado", new { estado = "atendida" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync($"/api/consultas/{c1.Id}/estado", new { estado = "remarcada" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync($"/api/consultas/{c1.Id}/estado", new { estado = "sumiu" })).StatusCode);

        await Ler<Consulta>(await dono.PostAsJsonAsync($"/api/consultas/{c1.Id}/estado", new { estado = "cancelada", motivo = "paciente pediu" }));
        // Cancelada é final: não confirma mais.
        var r = await dono.PostAsJsonAsync($"/api/consultas/{c1.Id}/estado", new { estado = "confirmada" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("cancelada", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        // O horário ficou livre: outra marcação entra.
        await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T08:00" }), HttpStatusCode.Created);

        var det = await dono.GetFromJsonAsync<Detalhe>($"/api/consultas/{c1.Id}");
        Assert.Equal(["agendada", "confirmada", "cancelada"], det!.Historico.Select(e => e.Para));
        Assert.Equal("paciente pediu", det.Historico[^1].Motivo);
        Assert.All(det.Historico, e => Assert.NotNull(e.UsuarioNome));
    }

    [Fact]
    public async Task NADA_SE_MARCA_NO_PASSADO_NEM_POR_ENCAIXE()
    {
        var (_, dono, prof, paciente) = await PreparaAsync("Passado");
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = "2020-03-02T08:00", forcarEncaixe = true })).StatusCode);
    }

    // ============================================================ remarcar
    [Fact]
    public async Task REMARCAR_LIGA_AS_DUAS_E_A_ANTIGA_FICA_REMARCADA()
    {
        var (_, dono, prof, paciente) = await PreparaAsync("Remarcar");
        var antiga = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T08:00" }), HttpStatusCode.Created);

        // Meia hora depois, cruzando o próprio horário antigo: a antiga libera o lugar antes.
        var nova = await Ler<Consulta>(await dono.PostAsJsonAsync($"/api/consultas/{antiga.Id}/remarcar",
            new { inicio = $"{Segunda}T08:15", motivo = "pediu mais tarde" }), HttpStatusCode.Created);
        Assert.Equal(antiga.Id, nova.OrigemId);
        Assert.Equal(antiga.Inicio, nova.OrigemInicio);
        Assert.Equal(paciente, nova.PacienteId);
        Assert.Equal("agendada", nova.Estado);

        var velha = await dono.GetFromJsonAsync<Detalhe>($"/api/consultas/{antiga.Id}");
        Assert.Equal("remarcada", velha!.Consulta.Estado);
        Assert.Equal(nova.Id, velha.Consulta.RemarcadaParaId);

        // Remarcada não se remarca de novo.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync($"/api/consultas/{antiga.Id}/remarcar",
            new { inicio = $"{Segunda}T10:00" })).StatusCode);

        // Remarcar para um horário ocupado: 409, e NADA muda (a nova continua agendada).
        await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T10:00" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync($"/api/consultas/{nova.Id}/remarcar",
            new { inicio = $"{Segunda}T10:00" })).StatusCode);
        Assert.Equal("agendada", (await dono.GetFromJsonAsync<Detalhe>($"/api/consultas/{nova.Id}"))!.Consulta.Estado);
    }

    // ============================================================ encaixe
    [Fact]
    public async Task ENCAIXE_SO_COM_O_GESTO_E_QUEM_FORCOU_FICA_NA_TRILHA()
    {
        var (c, dono, prof, paciente) = await PreparaAsync("Encaixe");
        await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, paciente = new { nome = "Carla Antes" }, inicio = $"{Segunda}T09:00" }), HttpStatusCode.Created);

        // Sem pedir encaixe: 409 com os motivos.
        var sem = await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:00" });
        Assert.Equal(HttpStatusCode.Conflict, sem.StatusCode);

        // A recepção, sem o gesto (o dono tirou dela): 403.
        await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes", new { permissao = "forcar_encaixe", concedida = false });
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:00", forcarEncaixe = true })).StatusCode);

        // O dono força: entra, marcado como encaixe, e a trilha diz quem e por cima de quê.
        var enc = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:00", forcarEncaixe = true }), HttpStatusCode.Created);
        Assert.True(enc.Encaixe);
        Assert.Equal(1, await ContarAsync(
            $"SELECT count(*)::int AS \"Value\" FROM eventos_acesso WHERE acao = 'encaixe_forcado' AND usuario_id = {c.Dono.Id} AND alvo = 'consulta:{enc.Id}:ocupado'"));

        // Fora da grade também é encaixe (sem sobrepor ninguém).
        var cedo = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T07:00", forcarEncaixe = true }), HttpStatusCode.Created);
        Assert.True(cedo.Encaixe);

        // Pedir encaixe num horário livre não vira encaixe.
        var livre = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T10:00", forcarEncaixe = true }), HttpStatusCode.Created);
        Assert.False(livre.Encaixe);
    }

    // ============================================================ bloqueio só avisa
    [Fact]
    public async Task BLOQUEIO_SOBRE_CONSULTA_LISTA_A_AFETADA_E_NAO_CANCELA()
    {
        var (_, dono, prof, paciente) = await PreparaAsync("Afetadas");
        var c1 = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T09:00" }), HttpStatusCode.Created);

        var b = await Ler<Bloqueio>(await dono.PostAsJsonAsync("/api/bloqueios",
            new { profissionalId = prof, tipo = "congresso", inicio = $"{Segunda}T08:30", fim = $"{Segunda}T10:00" }), HttpStatusCode.Created);
        var af = Assert.Single(b.ConsultasAfetadas!);
        Assert.Equal(c1.Id, af.Id);
        Assert.Equal("Ana Paciente", af.PacienteNome);
        Assert.Equal($"{Segunda}T09:00", af.Inicio);

        // Ninguém cancelou nada.
        Assert.Equal("agendada", (await dono.GetFromJsonAsync<Detalhe>($"/api/consultas/{c1.Id}"))!.Consulta.Estado);

        // Simular a grade nova mostra o conflito ANTES de salvar, e não grava nada.
        var antes = await dono.GetStringAsync($"/api/profissionais/{prof}/grade");
        var sim = await Ler<Dictionary<string, object>>(await dono.PostAsJsonAsync($"/api/profissionais/{prof}/grade/simular", new
        {
            turnos = new[] { new { diaSemana = 2, inicio = "08:00", fim = "12:00" } }
        }));
        Assert.Equal(2, ((System.Text.Json.JsonElement)sim["consultasAfetadas"]).GetArrayLength());
        Assert.Equal(antes, await dono.GetStringAsync($"/api/profissionais/{prof}/grade"));
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync($"/api/profissionais/{prof}/grade/simular", new
        {
            turnos = new[] { new { diaSemana = 2, inicio = "08:00", fim = "12:00" }, new { diaSemana = 2, inicio = "11:00", fim = "13:00" } }
        })).StatusCode);

        // Grade nova que tira a manhã de segunda: a consulta das 09:00 e a das 11:30 aparecem.
        var grade = await Ler<Dictionary<string, object>>(await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade", new
        {
            turnos = new[] { new { diaSemana = 2, inicio = "08:00", fim = "12:00" } }
        }));
        Assert.Contains("consultasAfetadas", grade.Keys);
        Assert.Equal(2, ((System.Text.Json.JsonElement)grade["consultasAfetadas"]).GetArrayLength());
    }

    // ============================================================ retorno
    [Fact]
    public async Task RETORNO_PELO_PROPRIO_MEDICO_E_MARCADO_DEPOIS()
    {
        var (c, dono, prof, paciente) = await PreparaAsync("Retorno");
        var consulta = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T08:00" }), HttpStatusCode.Created);

        // Médico que não é o da consulta: 403. Ligado ao profissional: pode.
        var medico = await api.ComoAsync(c.Medico.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PutAsJsonAsync($"/api/consultas/{consulta.Id}/retorno", new { prazoDias = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await dono.PutAsJsonAsync($"/api/profissionais/{prof}",
            new { nome = "Dra. Reserva", duracaoPadraoMinutos = 30, cor = "#2563eb", ativo = true, usuarioId = c.Medico.Id })).StatusCode);
        var comRetorno = await Ler<Consulta>(await medico.PutAsJsonAsync($"/api/consultas/{consulta.Id}/retorno", new { prazoDias = 30 }));
        Assert.Equal("2030-04-10", comRetorno.RetornoAte);

        // O médico não marca consulta (não agenda).
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T10:00" })).StatusCode);

        var ret = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, retornoDeId = consulta.Id, inicio = "2030-04-08T08:00" }), HttpStatusCode.Created);
        Assert.Equal(paciente, ret.PacienteId);
        Assert.Equal(consulta.Id, ret.RetornoDeId);
    }

    // ============================================================ isolamento
    [Fact]
    public async Task OUTRA_CLINICA_E_404_E_O_BANCO_RECUSA_CONSULTA_CRUZADA()
    {
        var (a, dono, prof, paciente) = await PreparaAsync("ConsIsoA");
        var c1 = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = paciente, inicio = $"{Segunda}T08:00" }), HttpStatusCode.Created);

        var b = await Semente.ClinicaAsync("ConsIsoB");
        var donoB = await api.ComoAsync(b.Dono.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/consultas/{c1.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PostAsJsonAsync($"/api/consultas/{c1.Id}/estado", new { estado = "cancelada" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PostAsJsonAsync($"/api/consultas/{c1.Id}/remarcar", new { inicio = $"{Segunda}T10:00" })).StatusCode);
        Assert.Empty((await donoB.GetFromJsonAsync<List<Consulta>>($"/api/consultas?de={Segunda}"))!);

        var profB = (await (await donoB.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. B" })).Content.ReadFromJsonAsync<Prof>())!;
        await donoB.PutAsJsonAsync($"/api/profissionais/{profB.Id}/grade", new { turnos = new[] { new { diaSemana = 1, inicio = "08:00", fim = "12:00" } } });
        // Paciente de A numa consulta de B: 404 pela API…
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PostAsJsonAsync("/api/consultas",
            new { profissionalId = profB.Id, pacienteId = paciente, inicio = $"{Segunda}T08:00" })).StatusCode);

        // …e o banco também recusa, escrevendo direto: a FK composta não fecha.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO consultas (clinica_id, profissional_id, paciente_id, inicio, fim, estado, encaixe, criado_em, atualizado_em)
             VALUES ({b.Id}, {profB.Id}, {paciente}, '2030-03-11 13:00:00+00', '2030-03-11 13:30:00+00', 'agendada', false, now(), now())
             """));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);

        // Lista da A tem as duas consultas da segunda, em hora local.
        var lista = (await dono.GetFromJsonAsync<List<Consulta>>($"/api/consultas?de={Segunda}&profissionalId={prof}"))!;
        Assert.Equal([$"{Segunda}T08:00", $"{Segunda}T11:30"], lista.Select(x => x.Inicio));
        Assert.Equal("(84) 98888-7777", lista[0].PacienteTelefone);
    }
}
