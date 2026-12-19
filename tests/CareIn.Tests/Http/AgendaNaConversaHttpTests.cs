using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>Revisão de telas (Muse, 2026-12-19), item 4: a conversa aberta traz, para cada paciente do
/// número, a próxima consulta e as ações já decididas pelo backend (confirmar, remarcar, marcar,
/// lista de espera). O passado e o que já acabou não contam como "próxima".</summary>
[Collection("banco")]
public sealed class AgendaNaConversaHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Id_(long Id);
    private sealed record Acoes(bool Confirmar, bool Remarcar, bool Marcar, bool ListaDeEspera);
    private sealed record Proxima(long Id, string Inicio, string Fim, string ProfissionalNome, string Estado);
    private sealed record Agenda(long PacienteId, string Nome, Proxima? Proxima, bool NaListaDeEspera, Acoes Acoes);
    private sealed record Aberta(List<Agenda>? Agenda);

    private static async Task<long> ConversaAsync(long clinicaId, string telefone)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var x = new Conexao
        {
            ClinicaId = clinicaId, Nome = "Recepção", Canal = CanalWhatsapp.Evolution,
            InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado
        };
        db.Conexoes.Add(x);
        await db.SaveChangesAsync();
        var c = new Conversa
        {
            ClinicaId = clinicaId, ConexaoId = x.Id, Telefone = telefone, TelefoneChave = CanonicalizadorTelefone.Chave(telefone),
            NomePerfil = "Ju", UltimaEntradaEm = DateTime.UtcNow, UltimaMensagemEm = DateTime.UtcNow, CriadoEm = DateTime.UtcNow
        };
        db.Conversas.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    [Fact]
    public async Task A_CONVERSA_MOSTRA_A_PROXIMA_CONSULTA_E_O_QUE_DA_PARA_FAZER()
    {
        var c = await Semente.ClinicaAsync("ConvAgenda");
        var conversa = await ConversaAsync(c.Id, "5584988887777");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        // Sem paciente cadastrado: lista vazia (a tela oferece cadastrar).
        Assert.Empty((await recepcao.GetFromJsonAsync<Aberta>($"/api/conversas/{conversa}"))!.Agenda!);

        var prof = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia Rocha", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Id_>())!.Id;
        (await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "07:00", fim = "19:00" })
        })).EnsureSuccessStatusCode();

        // Mãe e filha no mesmo número: a mãe com consulta, a filha sem.
        var mae = (await (await recepcao.PostAsJsonAsync("/api/pacientes", new { nome = "Júlia Souza", telefone = "(84) 98888-7777" }))
            .Content.ReadFromJsonAsync<Id_>())!.Id;
        var filha = (await (await recepcao.PostAsJsonAsync("/api/pacientes", new { nome = "Bia Souza", telefone = "(84) 98888-7777" }))
            .Content.ReadFromJsonAsync<Id_>())!.Id;
        var dia = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd");
        var r = await recepcao.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = mae, inicio = $"{dia}T10:00" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var consulta = (await r.Content.ReadFromJsonAsync<Id_>())!.Id;
        // Uma segunda, depois: a próxima continua sendo a primeira.
        Assert.Equal(HttpStatusCode.Created, (await recepcao.PostAsJsonAsync("/api/consultas",
            new { profissionalId = prof, pacienteId = mae, inicio = $"{DateTime.UtcNow.AddDays(9):yyyy-MM-dd}T10:00" })).StatusCode);

        var agenda = (await recepcao.GetFromJsonAsync<Aberta>($"/api/conversas/{conversa}"))!.Agenda!;
        var daMae = agenda.Single(a => a.PacienteId == mae);
        Assert.Equal(consulta, daMae.Proxima!.Id);
        Assert.Equal($"{dia}T10:00", daMae.Proxima.Inicio);
        Assert.Equal($"{dia}T10:30", daMae.Proxima.Fim);
        Assert.Equal("Dra. Lia Rocha", daMae.Proxima.ProfissionalNome);
        Assert.Equal("agendada", daMae.Proxima.Estado);
        Assert.Equal(new Acoes(Confirmar: true, Remarcar: true, Marcar: false, ListaDeEspera: true), daMae.Acoes);
        var daFilha = agenda.Single(a => a.PacienteId == filha);
        Assert.Null(daFilha.Proxima);
        Assert.Equal(new Acoes(Confirmar: false, Remarcar: false, Marcar: true, ListaDeEspera: true), daFilha.Acoes);

        // Confirmada: não se confirma de novo, mas ainda remarca. Filha na lista: a ação some.
        (await recepcao.PostAsJsonAsync($"/api/consultas/{consulta}/estado", new { estado = "confirmada" })).EnsureSuccessStatusCode();
        (await recepcao.PostAsJsonAsync("/api/lista-espera", new { pacienteId = filha, profissionalId = prof })).EnsureSuccessStatusCode();

        agenda = (await recepcao.GetFromJsonAsync<Aberta>($"/api/conversas/{conversa}"))!.Agenda!;
        daMae = agenda.Single(a => a.PacienteId == mae);
        Assert.Equal("confirmada", daMae.Proxima!.Estado);
        Assert.Equal(new Acoes(Confirmar: false, Remarcar: true, Marcar: false, ListaDeEspera: true), daMae.Acoes);
        daFilha = agenda.Single(a => a.PacienteId == filha);
        Assert.True(daFilha.NaListaDeEspera);
        Assert.False(daFilha.Acoes.ListaDeEspera);

        // Cancelada: a próxima passa a ser a seguinte.
        (await recepcao.PostAsJsonAsync($"/api/consultas/{consulta}/estado", new { estado = "cancelada" })).EnsureSuccessStatusCode();
        agenda = (await recepcao.GetFromJsonAsync<Aberta>($"/api/conversas/{conversa}"))!.Agenda!;
        Assert.NotEqual(consulta, agenda.Single(a => a.PacienteId == mae).Proxima!.Id);
    }
}
