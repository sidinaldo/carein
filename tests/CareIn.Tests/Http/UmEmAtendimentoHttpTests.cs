using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== ENCERRAR E CHAMAR =====================
///
/// Decisão do Sidinaldo (2026-12-19): chamar com outro paciente ainda em atendimento no MESMO
/// profissional continua permitido. "Encerrar e chamar" é a opção a mais: encerra quem está e chama
/// este numa transação. Atendimento esquecido de dia anterior aparece na sala de espera, sem nada se
/// encerrar sozinho.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class UmEmAtendimentoHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Pac(long Id);
    private sealed record Consulta(long Id, string Estado);
    private sealed record Item(long ConsultaId, string Paciente, string Estado, bool PodeChamar, string? EncerraAntes, bool ChamadaTravada);
    private sealed record Esquecido(long ConsultaId, string Data, string Paciente, string Estado, bool PodeFinalizar);
    private sealed record Sala(List<Item> NaSala, List<Item> EmAtendimento, List<Esquecido> Esquecidos, int TotalEsquecidos = 0);
    private sealed record Recusa(string Erro);
    private sealed record Cenario(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof, string Hoje);

    private static string FusoDoMeioDia()
    {
        var d = 12 - DateTime.UtcNow.Hour;
        return d == 0 ? "Etc/GMT" : $"Etc/GMT{(d > 0 ? "-" : "+")}{Math.Abs(d)}";
    }

    private async Task<long> ProfissionalAsync(HttpClient dono, string nome)
    {
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome, duracaoPadraoMinutos = 30 })).Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "06:00", fim = "20:00" })
        })).EnsureSuccessStatusCode();
        return p.Id;
    }

    private async Task<Cenario> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var fuso = FusoDoMeioDia();
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = $"Clínica {marca}", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var prof = await ProfissionalAsync(dono, "Dra. Lia Rocha");
        var hoje = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(fuso)));
        return new Cenario(c, dono, prof, hoje.ToString("yyyy-MM-dd"));
    }

    /// <summary>Marca hoje e faz o check-in: o paciente fica na sala, pronto para ser chamado.</summary>
    private static async Task<long> NaSalaAsync(Cenario c, string nome, string hora, long? prof = null)
    {
        var pac = (await (await c.Dono.PostAsJsonAsync("/api/pacientes", new { nome })).Content.ReadFromJsonAsync<Pac>())!;
        var r = await c.Dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof ?? c.Prof, pacienteId = pac.Id, inicio = $"{c.Hoje}T{hora}" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Content.ReadFromJsonAsync<Consulta>())!.Id;
        (await c.Dono.PostAsync($"/api/consultas/{id}/check-in", null)).EnsureSuccessStatusCode();
        return id;
    }

    private sealed record Acoes(bool Chamar, string? ChamadaTravadaPor);
    private sealed record Detalhe(Consulta Consulta, Acoes? Acoes = null);
    private sealed record Linha(long ConsultaId, string? Acao, string? Detalhe);
    private sealed record Fila(List<Linha> Itens);
    private sealed record Config(string Nome, string FusoHorario, bool TravaChamada);

    private static async Task TravarAsync(Cenario c, bool? trava)
    {
        var atual = (await c.Dono.GetFromJsonAsync<Config>("/api/clinica"))!;
        (await c.Dono.PutAsJsonAsync("/api/clinica", new { nome = atual.Nome, fusoHorario = atual.FusoHorario, travaChamada = trava })).EnsureSuccessStatusCode();
    }

    private static async Task<string> EstadoAsync(Cenario c, long id) =>
        (await (await c.Dono.GetAsync($"/api/consultas/{id}")).Content.ReadFromJsonAsync<Detalhe>())!.Consulta.Estado;

    [Fact]
    public async Task ENCERRAR_E_CHAMAR_TROCA_DE_UMA_VEZ_E_A_SALA_DIZ_QUEM_SAI()
    {
        var c = await PreparaAsync("UmAtend");
        var maria = await NaSalaAsync(c, "Maria das Graças Souza", "13:00");
        var jose = await NaSalaAsync(c, "José Carlos Pereira", "13:30");
        (await c.Dono.PostAsync($"/api/consultas/{maria}/chamar", null)).EnsureSuccessStatusCode();

        // A sala já avisa: chamar o José encerra a Maria.
        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        var naSala = Assert.Single(sala.NaSala);
        Assert.True(naSala.PodeChamar);
        Assert.Equal("Maria S.", naSala.EncerraAntes);

        (await c.Dono.PostAsync($"/api/consultas/{jose}/encerrar-e-chamar", null)).EnsureSuccessStatusCode();
        Assert.Equal("atendida", await EstadoAsync(c, maria));
        Assert.Equal("em_atendimento", await EstadoAsync(c, jose));

        // Os dois passos ficam na história da consulta, como se fossem feitos à mão.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        Assert.True(await db.ConsultasEventos.AnyAsync(e => e.ConsultaId == maria && e.Para == EstadoConsulta.Atendida));
        Assert.True(await db.ConsultasEventos.AnyAsync(e => e.ConsultaId == jose && e.Para == EstadoConsulta.EmAtendimento));
    }

    [Fact]
    public async Task PROFISSIONAIS_DIFERENTES_ATENDEM_AO_MESMO_TEMPO_E_SEM_NINGUEM_ENCERRAR_E_CHAMAR_SO_CHAMA()
    {
        var c = await PreparaAsync("UmAtendDois");
        var outro = await ProfissionalAsync(c.Dono, "Dr. Rui Prado");
        var a = await NaSalaAsync(c, "Ana Lima", "13:00");
        var b = await NaSalaAsync(c, "Bia Costa", "13:00", outro);
        (await c.Dono.PostAsync($"/api/consultas/{a}/chamar", null)).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{b}/encerrar-e-chamar", null)).EnsureSuccessStatusCode();
        Assert.Equal("em_atendimento", await EstadoAsync(c, a));
        Assert.Equal("em_atendimento", await EstadoAsync(c, b));
    }

    [Fact]
    public async Task CHAMAR_COM_O_PROFISSIONAL_EM_ATENDIMENTO_CONTINUA_PERMITIDO()
    {
        var c = await PreparaAsync("UmAtendLivre");
        var a = await NaSalaAsync(c, "Ana Lima", "13:00");
        var b = await NaSalaAsync(c, "Bia Costa", "13:30");
        (await c.Dono.PostAsync($"/api/consultas/{a}/chamar", null)).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{b}/chamar", null)).EnsureSuccessStatusCode();
        Assert.Equal("em_atendimento", await EstadoAsync(c, a));
        Assert.Equal("em_atendimento", await EstadoAsync(c, b));
    }

    [Fact]
    public async Task COM_A_TRAVA_LIGADA_SO_CHAMA_DEPOIS_DE_ENCERRAR_E_AS_TELAS_DIZEM_POR_QUE()
    {
        var c = await PreparaAsync("Trava");
        Assert.False((await c.Dono.GetFromJsonAsync<Config>("/api/clinica"))!.TravaChamada);
        await TravarAsync(c, true);
        await TravarAsync(c, null); // quem não manda o campo não desliga a trava
        Assert.True((await c.Dono.GetFromJsonAsync<Config>("/api/clinica"))!.TravaChamada);

        var outro = await ProfissionalAsync(c.Dono, "Dr. Rui Prado");
        var maria = await NaSalaAsync(c, "Maria das Graças Souza", "13:00");
        var jose = await NaSalaAsync(c, "José Carlos Pereira", "13:30");
        var bia = await NaSalaAsync(c, "Bia Costa", "13:00", outro);
        (await c.Dono.PostAsync($"/api/consultas/{maria}/chamar", null)).EnsureSuccessStatusCode();

        var recusa = await c.Dono.PostAsync($"/api/consultas/{jose}/chamar", null);
        Assert.Equal(HttpStatusCode.Conflict, recusa.StatusCode);
        Assert.Contains("Maria S.", (await recusa.Content.ReadFromJsonAsync<Recusa>())!.Erro);
        Assert.Equal("aguardando", await EstadoAsync(c, jose));

        // Sala, agenda e painel já sabem antes do clique; o outro profissional segue livre.
        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        var item = sala.NaSala.Single(i => i.ConsultaId == jose);
        Assert.False(item.PodeChamar);
        Assert.True(item.ChamadaTravada);
        Assert.Equal("Maria S.", item.EncerraAntes);
        Assert.True(sala.NaSala.Single(i => i.ConsultaId == bia).PodeChamar);
        var acoes = (await c.Dono.GetFromJsonAsync<Detalhe>($"/api/consultas/{jose}"))!.Acoes!;
        Assert.False(acoes.Chamar);
        Assert.Equal("Maria S.", acoes.ChamadaTravadaPor);
        var fila = (await c.Dono.GetFromJsonAsync<Fila>("/api/painel/fila-do-dia"))!;
        Assert.Null(fila.Itens.Single(i => i.ConsultaId == jose).Acao);
        Assert.Contains("Maria S.", fila.Itens.Single(i => i.ConsultaId == jose).Detalhe);
        Assert.Equal("chamar", fila.Itens.Single(i => i.ConsultaId == bia).Acao);

        (await c.Dono.PostAsync($"/api/consultas/{bia}/chamar", null)).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{maria}/finalizar", null)).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{jose}/chamar", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task COM_A_TRAVA_LIGADA_ENCERRAR_E_CHAMAR_VALE_E_DESLIGAR_LIBERA()
    {
        var c = await PreparaAsync("TravaTroca");
        await TravarAsync(c, true);
        var a = await NaSalaAsync(c, "Ana Lima", "13:00");
        var b = await NaSalaAsync(c, "Bia Costa", "13:30");
        var d = await NaSalaAsync(c, "Davi Melo", "14:00");
        (await c.Dono.PostAsync($"/api/consultas/{a}/chamar", null)).EnsureSuccessStatusCode();
        (await c.Dono.PostAsync($"/api/consultas/{b}/encerrar-e-chamar", null)).EnsureSuccessStatusCode();
        Assert.Equal("atendida", await EstadoAsync(c, a));
        Assert.Equal(HttpStatusCode.Conflict, (await c.Dono.PostAsync($"/api/consultas/{d}/chamar", null)).StatusCode);
        await TravarAsync(c, false);
        (await c.Dono.PostAsync($"/api/consultas/{d}/chamar", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task COM_A_TRAVA_LIGADA_DUAS_CHAMADAS_AO_MESMO_TEMPO_SO_UMA_PASSA()
    {
        var c = await PreparaAsync("TravaCorrida");
        await TravarAsync(c, true);
        var a = await NaSalaAsync(c, "Ana Lima", "13:00");
        var b = await NaSalaAsync(c, "Bia Costa", "13:30");
        var r = await Task.WhenAll(c.Dono.PostAsync($"/api/consultas/{a}/chamar", null), c.Dono.PostAsync($"/api/consultas/{b}/chamar", null));
        Assert.Single(r, x => x.IsSuccessStatusCode);
        Assert.Single(r, x => x.StatusCode == HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ESQUECIDO_DE_ONTEM_APARECE_E_NAO_SE_ENCERRA_SOZINHO()
    {
        var c = await PreparaAsync("UmAtendOntem");
        var hoje = await NaSalaAsync(c, "Hoje Chegou", "13:00");
        long ontem;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            var pac = new Paciente { ClinicaId = c.Clinica.Id, Nome = "Esquecida Ontem", Telefone = "5584988887777", CriadoEm = DateTime.UtcNow, AtualizadoEm = DateTime.UtcNow };
            db.Pacientes.Add(pac);
            await db.SaveChangesAsync();
            var inicio = DateTime.UtcNow.AddDays(-1);
            var cons = new CareIn.Core.Entidades.Consulta
            {
                ClinicaId = c.Clinica.Id, ProfissionalId = c.Prof, PacienteId = pac.Id, Inicio = inicio, Fim = inicio.AddMinutes(30),
                Estado = EstadoConsulta.EmAtendimento, ChegouEm = inicio, ChamadoEm = inicio, CriadoEm = inicio, AtualizadoEm = inicio
            };
            db.Consultas.Add(cons);
            await db.SaveChangesAsync();
            ontem = cons.Id;
        }

        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        var esquecido = Assert.Single(sala.Esquecidos);
        Assert.Equal(ontem, esquecido.ConsultaId);
        Assert.True(esquecido.PodeFinalizar);
        // O de ontem não entra no "Encerrar e chamar": sai pela faixa, um por um.
        Assert.Null(Assert.Single(sala.NaSala).EncerraAntes);

        // Nem com a trava ligada o de ontem prende a chamada de hoje.
        await TravarAsync(c, true);
        Assert.False(Assert.Single((await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!.NaSala).ChamadaTravada);

        // Ler a sala não muda nada; encerrar e chamar não toca no de ontem; o Encerrar da faixa resolve.
        Assert.Equal("em_atendimento", await EstadoAsync(c, ontem));
        (await c.Dono.PostAsync($"/api/consultas/{hoje}/encerrar-e-chamar", null)).EnsureSuccessStatusCode();
        Assert.Equal("em_atendimento", await EstadoAsync(c, ontem));
        Assert.Equal("em_atendimento", await EstadoAsync(c, hoje));
        (await c.Dono.PostAsync($"/api/consultas/{ontem}/finalizar", null)).EnsureSuccessStatusCode();
        Assert.Equal("atendida", await EstadoAsync(c, ontem));
        Assert.Empty((await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!.Esquecidos);
    }

    [Fact]
    public async Task ESQUECIDOS_ALEM_DO_TETO_DA_LISTA_CONTAM_NO_TOTAL_E_ELE_CAI_A_CADA_ENCERRADO()
    {
        var c = await PreparaAsync("UmAtendTeto");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            var pac = new Paciente { ClinicaId = c.Clinica.Id, Nome = "Muitos Dias", Telefone = "5584988887766", CriadoEm = DateTime.UtcNow, AtualizadoEm = DateTime.UtcNow };
            db.Pacientes.Add(pac);
            await db.SaveChangesAsync();
            for (var d = 1; d <= 22; d++)
            {
                var inicio = DateTime.UtcNow.AddDays(-d);
                db.Consultas.Add(new CareIn.Core.Entidades.Consulta
                {
                    ClinicaId = c.Clinica.Id, ProfissionalId = c.Prof, PacienteId = pac.Id, Inicio = inicio, Fim = inicio.AddMinutes(30),
                    Estado = EstadoConsulta.EmAtendimento, ChegouEm = inicio, ChamadoEm = inicio, CriadoEm = inicio, AtualizadoEm = inicio
                });
            }
            await db.SaveChangesAsync();
        }

        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Equal(20, sala.Esquecidos.Count);
        Assert.Equal(22, sala.TotalEsquecidos);
        (await c.Dono.PostAsync($"/api/consultas/{sala.Esquecidos[0].ConsultaId}/finalizar", null)).EnsureSuccessStatusCode();
        Assert.Equal(21, (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!.TotalEsquecidos);
    }

    [Fact]
    public async Task COM_VARIOS_EM_ATENDIMENTO_A_SALA_LISTA_TODOS_E_ENCERRAR_E_CHAMAR_FECHA_TODOS_DE_HOJE()
    {
        var c = await PreparaAsync("UmAtendVarios");
        var a = await NaSalaAsync(c, "Ana Lima", "13:00");
        var b = await NaSalaAsync(c, "Bia Costa", "13:30");
        var d = await NaSalaAsync(c, "Davi Melo", "14:00");
        var e = await NaSalaAsync(c, "Edu Prado", "14:30");
        foreach (var id in new[] { a, b, d }) (await c.Dono.PostAsync($"/api/consultas/{id}/chamar", null)).EnsureSuccessStatusCode();
        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Equal("Ana L., Bia C. e Davi M.", Assert.Single(sala.NaSala).EncerraAntes);
        (await c.Dono.PostAsync($"/api/consultas/{e}/encerrar-e-chamar", null)).EnsureSuccessStatusCode();
        foreach (var id in new[] { a, b, d }) Assert.Equal("atendida", await EstadoAsync(c, id));
        Assert.Equal("em_atendimento", await EstadoAsync(c, e));
    }

    [Fact]
    public async Task ENCERRAR_E_CHAMAR_DE_OUTRA_CLINICA_E_404()
    {
        var a = await PreparaAsync("UmAtendIsoA");
        var b = await PreparaAsync("UmAtendIsoB");
        var id = await NaSalaAsync(a, "Ana Lima", "13:00");
        Assert.Equal(HttpStatusCode.NotFound, (await b.Dono.PostAsync($"/api/consultas/{id}/encerrar-e-chamar", null)).StatusCode);
        Assert.Equal("aguardando", await EstadoAsync(a, id));
    }
}
