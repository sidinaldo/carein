using System.Net.Http.Json;
using System.Text.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>O menu só conta o que pede ação, e só para quem tem o gesto: conversas esperando
/// resposta (quem atende) e pacientes na sala esperando ser chamados (quem vê a agenda).</summary>
[Collection("banco")]
public sealed class MenuHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    [Fact]
    public async Task CONTA_CONVERSAS_ESPERANDO_E_QUEM_ESTA_NA_SALA_SO_PARA_QUEM_TEM_O_GESTO()
    {
        var c = await Semente.ClinicaAsync("MenuCont");
        var agora = DateTime.UtcNow;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var x = new Conexao { ClinicaId = c.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution,
                InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado };
            db.Conexoes.Add(x);
            await db.SaveChangesAsync();
            Conversa Conv(string fone, DateTime? aguardando) => new()
            {
                ClinicaId = c.Id, ConexaoId = x.Id, Telefone = fone, TelefoneChave = CanonicalizadorTelefone.Chave(fone),
                UltimaEntradaEm = agora, UltimaMensagemEm = agora, CriadoEm = agora, AguardandoDesde = aguardando
            };
            db.Conversas.AddRange(Conv("5584988880001", agora.AddMinutes(-5)), Conv("5584988880002", null));
            var prof = new Profissional { ClinicaId = c.Id, Nome = "Dra. Menu", Cor = "#2563eb", DuracaoPadraoMinutos = 30, Ativo = true };
            var pac = new Paciente { ClinicaId = c.Id, Nome = "Sala Um", Ativo = true, CriadoEm = agora };
            db.AddRange(prof, pac);
            await db.SaveChangesAsync();
            db.Consultas.Add(new Consulta { ClinicaId = c.Id, ProfissionalId = prof.Id, PacienteId = pac.Id, Inicio = agora, Fim = agora.AddMinutes(30),
                Estado = EstadoConsulta.Aguardando, CriadoEm = agora, AtualizadoEm = agora });
            await db.SaveChangesAsync();
        }

        var recepcao = await (await api.ComoAsync(c.Recepcionista.Email)).GetFromJsonAsync<JsonElement>("/api/menu/contadores");
        Assert.Equal((1, 1), (recepcao.GetProperty("conversas").GetInt32(), recepcao.GetProperty("sala").GetInt32()));

        var medico = await (await api.ComoAsync(c.Medico.Email)).GetFromJsonAsync<JsonElement>("/api/menu/contadores");
        Assert.Equal(JsonValueKind.Null, medico.GetProperty("conversas").ValueKind);
    }
}
