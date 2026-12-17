using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>Fase 3, bloco 2, pela API: a configuração (desligada por padrão, só de quem configura a
/// clínica, número e template validados) e o ciclo do lembrete junto com a consulta — nasce ao marcar,
/// é descartado ao cancelar, troca de consulta ao remarcar e, no portal com aprovação, só nasce quando
/// a recepção aprova.</summary>
[Collection("banco")]
public sealed class LembretesHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Consulta(long Id, string Estado);
    private sealed record Lembrete(string Tipo, string AgendadoPara, string Estado, string? Motivo, int Tentativas);
    private sealed record Detalhe(Consulta Consulta, List<Lembrete> Lembretes);
    private sealed record Config(bool Ativo, bool VesperaAtivo, bool DuasHorasAtivo, long? ConexaoId, string JanelaInicio,
        string JanelaFim, List<string> Avisos);
    private sealed record Recusa(string Erro);

    private static readonly string Dia = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(7).ToString("yyyy-MM-dd");

    private async Task<(Semente.ClinicaSemeada c, HttpClient dono, long prof)> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = $"Dra. {marca}", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "12:00" })
        })).EnsureSuccessStatusCode();
        return (c, dono, p.Id);
    }

    private static async Task<T> Ler<T>(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<HttpResponseMessage> Marcar(HttpClient quem, long prof, string hora) =>
        quem.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = prof, paciente = new { nome = "Lia Lembrete", telefone = "(84) 98111-2222" }, inicio = $"{Dia}T{hora}"
        });

    private static object Alteracao(bool ativo = true, long? conexaoId = null, long? modeloVespera = null,
        string inicio = "08:00", string fim = "20:00") => new
    {
        ativo, vesperaAtivo = true, duasHorasAtivo = true, conexaoId, modeloVesperaId = modeloVespera,
        modeloDuasHorasId = (long?)null, janelaInicio = inicio, janelaFim = fim
    };

    [Fact]
    public async Task CONFIGURACAO_NASCE_DESLIGADA_E_E_SO_DE_QUEM_CONFIGURA_A_CLINICA()
    {
        var (c, dono, _) = await PreparaAsync("LemCfg");
        var cfg = await Ler<Config>(await dono.GetAsync("/api/lembretes/configuracao"));
        Assert.False(cfg.Ativo);
        Assert.Equal("08:00", cfg.JanelaInicio);
        Assert.Equal("20:00", cfg.JanelaFim);
        Assert.Empty(cfg.Avisos);

        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/lembretes/configuracao")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PutAsJsonAsync("/api/lembretes/configuracao", Alteracao())).StatusCode);

        // Ligado sem número: salva, e o servidor avisa.
        cfg = await Ler<Config>(await dono.PutAsJsonAsync("/api/lembretes/configuracao", Alteracao(inicio: "07:30", fim: "19:00")));
        Assert.True(cfg.Ativo);
        Assert.Equal("07:30", cfg.JanelaInicio);
        Assert.Contains(cfg.Avisos, a => a.Contains("Nenhum número"));
    }

    [Fact]
    public async Task CONFIGURACAO_RECUSA_HORARIO_INVALIDO_E_NUMERO_DE_OUTRA_CLINICA()
    {
        var (_, dono, _) = await PreparaAsync("LemCfgRuim");
        var r = await dono.PutAsJsonAsync("/api/lembretes/configuracao", Alteracao(inicio: "20:00", fim: "08:00"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("início", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        var outra = await Semente.ClinicaAsync("LemCfgOutra");
        long conexaoDaOutra;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = outra.Id }))
        {
            var x = new Conexao
            {
                ClinicaId = outra.Id, Nome = "Outra", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}",
                Status = StatusConexao.Conectado
            };
            db.Conexoes.Add(x);
            await db.SaveChangesAsync();
            conexaoDaOutra = x.Id;
        }
        Assert.Equal(HttpStatusCode.NotFound,
            (await dono.PutAsJsonAsync("/api/lembretes/configuracao", Alteracao(conexaoId: conexaoDaOutra))).StatusCode);
    }

    [Fact]
    public async Task LEMBRETES_NASCEM_COM_A_CONSULTA_E_SAO_DESCARTADOS_AO_CANCELAR()
    {
        var (_, dono, prof) = await PreparaAsync("LemCiclo");
        var consulta = await Ler<Consulta>(await Marcar(dono, prof, "10:00"), HttpStatusCode.Created);

        var detalhe = await Ler<Detalhe>(await dono.GetAsync($"/api/consultas/{consulta.Id}"));
        Assert.Equal(["d1", "h2"], detalhe.Lembretes.Select(l => l.Tipo));
        Assert.All(detalhe.Lembretes, l => Assert.Equal("pendente", l.Estado));
        var vespera = DateOnly.Parse(Dia).AddDays(-1).ToString("yyyy-MM-dd");
        Assert.Equal($"{vespera}T10:00", detalhe.Lembretes[0].AgendadoPara);
        Assert.Equal($"{Dia}T08:00", detalhe.Lembretes[1].AgendadoPara);

        (await dono.PostAsJsonAsync($"/api/consultas/{consulta.Id}/estado", new { estado = "cancelada" })).EnsureSuccessStatusCode();
        detalhe = await Ler<Detalhe>(await dono.GetAsync($"/api/consultas/{consulta.Id}"));
        Assert.All(detalhe.Lembretes, l =>
        {
            Assert.Equal("descartado", l.Estado);
            Assert.Equal("A consulta está cancelada.", l.Motivo);
        });
    }

    [Fact]
    public async Task REMARCAR_DESCARTA_OS_DA_ANTIGA_E_PLANEJA_OS_DA_NOVA()
    {
        var (_, dono, prof) = await PreparaAsync("LemRemarca");
        var antiga = await Ler<Consulta>(await Marcar(dono, prof, "10:00"), HttpStatusCode.Created);
        var nova = await Ler<Consulta>(await dono.PostAsJsonAsync($"/api/consultas/{antiga.Id}/remarcar",
            new { inicio = $"{Dia}T11:00" }), HttpStatusCode.Created);

        var deAntiga = await Ler<Detalhe>(await dono.GetAsync($"/api/consultas/{antiga.Id}"));
        Assert.All(deAntiga.Lembretes, l => Assert.Equal("descartado", l.Estado));
        var daNova = await Ler<Detalhe>(await dono.GetAsync($"/api/consultas/{nova.Id}"));
        Assert.Equal(2, daNova.Lembretes.Count);
        Assert.All(daNova.Lembretes, l => Assert.Equal("pendente", l.Estado));
        Assert.Equal($"{Dia}T09:00", daNova.Lembretes[1].AgendadoPara);
    }

    [Fact]
    public async Task PEDIDO_DO_PORTAL_SO_GANHA_LEMBRETE_QUANDO_A_RECEPCAO_APROVA()
    {
        var (c, dono, prof) = await PreparaAsync("LemPortal");
        (await dono.PutAsJsonAsync("/api/clinica", new
        {
            nome = "Clínica LemPortal", fusoHorario = "America/Fortaleza", portalAtivo = true, portalExigeAprovacao = true
        })).EnsureSuccessStatusCode();
        var anonimo = api.CreateClient();
        (await anonimo.PostAsJsonAsync($"/api/portal/{c.Slug}/marcar",
            new { profissionalId = prof, inicio = $"{Dia}T09:00", nome = "Rui Portal", whatsapp = "(84) 99777-3333" }))
            .EnsureSuccessStatusCode();

        long id;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
            id = await db.Consultas.Where(x => x.ProfissionalId == prof).Select(x => x.Id).SingleAsync();

        Assert.Empty((await Ler<Detalhe>(await dono.GetAsync($"/api/consultas/{id}"))).Lembretes);
        (await dono.PostAsJsonAsync($"/api/consultas/{id}/estado", new { estado = "agendada" })).EnsureSuccessStatusCode();
        Assert.Equal(2, (await Ler<Detalhe>(await dono.GetAsync($"/api/consultas/{id}"))).Lembretes.Count);
    }

    [Fact]
    public async Task CONSULTA_EM_POUCO_TEMPO_NAO_GANHA_O_LEMBRETE_DA_VESPERA()
    {
        var (_, dono, prof) = await PreparaAsync("LemPerto");
        // Amanhã, hora da clínica: a véspera já passou (é hoje, antes ou depois de agora); só conferimos
        // que nada nasce no passado.
        var amanha = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(1).ToString("yyyy-MM-dd");
        var r = await dono.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = prof, paciente = new { nome = "Lia Perto", telefone = "(84) 98111-3333" }, inicio = $"{amanha}T08:00"
        });
        var consulta = await Ler<Consulta>(r, HttpStatusCode.Created);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var lembretes = await db.Lembretes.IgnoreQueryFilters().Where(l => l.ConsultaId == consulta.Id).ToListAsync();
        Assert.All(lembretes, l => Assert.True(l.AgendadoPara > DateTime.UtcNow.AddMinutes(-1)));
    }
}
