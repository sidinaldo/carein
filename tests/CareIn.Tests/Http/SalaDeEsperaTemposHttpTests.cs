using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== SALA DE ESPERA: TEMPOS E AÇÕES RÁPIDAS =====================
///
/// Pedido do Muse (2026-12-19): "Esperando há X min" enganava quando o paciente chegou cedo. A sala
/// separa "chegou cedo, faltam X min para o horário" da espera DEPOIS do horário (contada do horário,
/// ou da chegada se chegou depois). Em atendimento mostra há quanto tempo. Ações rápidas no cartão:
/// falta (a chegar, depois do horário, só quem agenda), ficha (quem vê pacientes) e a conversa de
/// WhatsApp (só quem atende conversas).
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class SalaDeEsperaTemposHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Item(long ConsultaId, string Paciente, int? EsperaMinutos, int? FaltamMinutos, int? AlemDoHorarioMinutos,
        int? EmAtendimentoMinutos, int? ChegouAtrasadoMinutos, bool PodeMarcarFalta, bool PodeVerFicha, long? ConversaId);
    private sealed record Sala(List<Item> AChegar, List<Item> NaSala, List<Item> EmAtendimento);
    private sealed record Prof(long Id);

    private sealed record Cenario(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof);

    private async Task<Cenario> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        // Fuso em que agora é meio-dia: dá para ter consulta de hoje antes e depois de agora.
        var d = 12 - DateTime.UtcNow.Hour;
        var fuso = d == 0 ? "Etc/GMT" : $"Etc/GMT{(d > 0 ? "-" : "+")}{Math.Abs(d)}";
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = $"Clínica {marca}", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var prof = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia Rocha", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        return new Cenario(c, dono, prof.Id);
    }

    /// <summary>Grava direto (a regra não deixa marcar no passado): horário em minutos a partir de agora.</summary>
    private static async Task<long> ConsultaAsync(Cenario c, string nome, int inicioMin, EstadoConsulta estado,
        int? chegouMin = null, int? chamadoMin = null, string? telefone = null)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        var agora = DateTime.UtcNow;
        var pac = new Paciente { ClinicaId = c.Clinica.Id, Nome = nome, Telefone = telefone, CriadoEm = agora, AtualizadoEm = agora };
        db.Pacientes.Add(pac);
        await db.SaveChangesAsync();
        var inicio = agora.AddMinutes(inicioMin);
        var cons = new Consulta
        {
            ClinicaId = c.Clinica.Id, ProfissionalId = c.Prof, PacienteId = pac.Id, Inicio = inicio, Fim = inicio.AddMinutes(15),
            Estado = estado, ChegouEm = chegouMin is { } ch ? agora.AddMinutes(ch) : null,
            ChamadoEm = chamadoMin is { } cm ? agora.AddMinutes(cm) : null, CriadoEm = agora, AtualizadoEm = agora
        };
        db.Consultas.Add(cons);
        await db.SaveChangesAsync();
        return cons.Id;
    }

    [Fact]
    public async Task CHEGOU_CEDO_NAO_E_ESPERA_E_DEPOIS_DO_HORARIO_CONTA_DO_HORARIO()
    {
        var c = await PreparaAsync("SalaTempos");
        // Chegou há 10 min para um horário daqui a 35 min: falta para o horário, não espera.
        var cedo = await ConsultaAsync(c, "Ana Cedo", 35, EstadoConsulta.Aguardando, chegouMin: -10);
        // Chegou há 50 min para um horário que foi há 20 min: espera de 20 (desde o horário), não de 50.
        var antes = await ConsultaAsync(c, "Bia Antes", -20, EstadoConsulta.Aguardando, chegouMin: -50);
        // Chegou atrasada (5 min atrás, horário há 40): espera desde a chegada.
        var tarde = await ConsultaAsync(c, "Caio Tarde", -40, EstadoConsulta.Aguardando, chegouMin: -5);

        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        var a = sala.NaSala.Single(i => i.ConsultaId == cedo);
        Assert.InRange(a.FaltamMinutos!.Value, 34, 36);
        Assert.Null(a.AlemDoHorarioMinutos);
        Assert.InRange(a.EsperaMinutos!.Value, 9, 10);

        var b = sala.NaSala.Single(i => i.ConsultaId == antes);
        Assert.Null(b.FaltamMinutos);
        Assert.InRange(b.AlemDoHorarioMinutos!.Value, 19, 20);

        var t = sala.NaSala.Single(i => i.ConsultaId == tarde);
        Assert.InRange(t.AlemDoHorarioMinutos!.Value, 4, 5);
        // e o atraso dele aparece: chegou 35 min depois do horário
        Assert.InRange(t.ChegouAtrasadoMinutos!.Value, 34, 36);
        Assert.Null(b.ChegouAtrasadoMinutos);
    }

    [Fact]
    public async Task EM_ATENDIMENTO_DIZ_HA_QUANTO_TEMPO()
    {
        var c = await PreparaAsync("SalaAtendendo");
        var id = await ConsultaAsync(c, "Davi Atendido", -30, EstadoConsulta.EmAtendimento, chegouMin: -35, chamadoMin: -25);
        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.InRange(sala.EmAtendimento.Single(i => i.ConsultaId == id).EmAtendimentoMinutos!.Value, 24, 25);
    }

    [Fact]
    public async Task FALTA_SO_DEPOIS_DO_HORARIO_E_SO_PARA_QUEM_AGENDA()
    {
        var c = await PreparaAsync("SalaFalta");
        var passou = await ConsultaAsync(c, "Eva Passou", -15, EstadoConsulta.Confirmada);
        var futura = await ConsultaAsync(c, "Fábio Futuro", 40, EstadoConsulta.Agendada);

        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.True(sala.AChegar.Single(i => i.ConsultaId == passou).PodeMarcarFalta);
        Assert.False(sala.AChegar.Single(i => i.ConsultaId == futura).PodeMarcarFalta);

        // O médico vê a sala, mas não dá falta (quem agenda dá).
        var medico = await api.ComoAsync(c.Clinica.Medico.Email);
        var vistaMedico = (await medico.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.All(vistaMedico.AChegar, i => Assert.False(i.PodeMarcarFalta));
        Assert.All(vistaMedico.AChegar, i => Assert.True(i.PodeVerFicha));

        // A falta pela rota de sempre: sai de "a chegar".
        (await c.Dono.PostAsJsonAsync($"/api/consultas/{passou}/estado", new { estado = "faltou" })).EnsureSuccessStatusCode();
        sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.DoesNotContain(sala.AChegar, i => i.ConsultaId == passou);
    }

    [Fact]
    public async Task CONVERSA_DO_PACIENTE_SO_PARA_QUEM_ATENDE_CONVERSAS_E_SO_DA_PROPRIA_CLINICA()
    {
        var c = await PreparaAsync("SalaConversa");
        var outra = await Semente.ClinicaAsync("SalaConversaOutra");
        const string tel = "5584988887777";
        var comConversa = await ConsultaAsync(c, "Gil Conversa", 30, EstadoConsulta.Agendada, telefone: tel);
        var semConversa = await ConsultaAsync(c, "Hugo Sem", 50, EstadoConsulta.Agendada, telefone: "5584977776666");

        long conversaId;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var chave = (await db.Pacientes.IgnoreQueryFilters().SingleAsync(p => p.ClinicaId == c.Clinica.Id && p.Nome == "Gil Conversa")).Telefone!;
            Conversa Nova(long clinica, long conexao, DateTime quando) => new()
            {
                ClinicaId = clinica, ConexaoId = conexao, Telefone = tel, TelefoneChave = chave, UltimaMensagemEm = quando, CriadoEm = quando
            };
            Conexao Conexao(long clinica, string nome) => new()
            {
                ClinicaId = clinica, Nome = nome, Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado
            };
            var x1 = Conexao(c.Clinica.Id, "Recepção");
            var x2 = Conexao(c.Clinica.Id, "Segundo");
            var xOutra = Conexao(outra.Id, "Outra");
            db.Conexoes.AddRange(x1, x2, xOutra);
            await db.SaveChangesAsync();
            var velha = Nova(c.Clinica.Id, x1.Id, DateTime.UtcNow.AddDays(-3));
            var recente = Nova(c.Clinica.Id, x2.Id, DateTime.UtcNow.AddHours(-1));
            // Mesmo telefone em OUTRA clínica, mais recente ainda: nunca aparece aqui.
            var deOutra = Nova(outra.Id, xOutra.Id, DateTime.UtcNow);
            db.Conversas.AddRange(velha, recente, deOutra);
            await db.SaveChangesAsync();
            conversaId = recente.Id;
        }

        var sala = (await c.Dono.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!;
        Assert.Equal(conversaId, sala.AChegar.Single(i => i.ConsultaId == comConversa).ConversaId);
        Assert.Null(sala.AChegar.Single(i => i.ConsultaId == semConversa).ConversaId);

        var recepcao = await api.ComoAsync(c.Clinica.Recepcionista.Email);
        Assert.Equal(conversaId, (await recepcao.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!.AChegar.Single(i => i.ConsultaId == comConversa).ConversaId);

        // O médico não atende conversas: não recebe nem o id.
        var medico = await api.ComoAsync(c.Clinica.Medico.Email);
        Assert.All((await medico.GetFromJsonAsync<Sala>("/api/sala-de-espera"))!.AChegar, i => Assert.Null(i.ConversaId));
    }
}
