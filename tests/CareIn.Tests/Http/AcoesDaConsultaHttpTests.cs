using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== AÇÕES DO PAINEL DA CONSULTA =====================
///
/// Pedido do Muse (2026-12-19, revisão completa, item 2): o painel da consulta mostra as ações que
/// cabem na situação. Quem decide é o servidor (estado, hora e permissão), com as mesmas regras das
/// rotas de ação; o painel só desenha.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class AcoesDaConsultaHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Acoes(bool Aprovar, bool Confirmar, bool Chegou, bool Chamar, bool DesfazerChegada, bool Encerrar,
        bool Atendida, bool Faltou, bool Remarcar, bool Cancelar, bool MarcarDeNovo);
    private sealed record Detalhe(Acoes Acoes, long? ConversaId);
    private sealed record Prof(long Id);
    private sealed record Cenario(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof);

    private async Task<Cenario> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        // Fuso em que agora é meio-dia: consulta de hoje antes e depois de agora.
        var d = 12 - DateTime.UtcNow.Hour;
        var fuso = d == 0 ? "Etc/GMT" : $"Etc/GMT{(d > 0 ? "-" : "+")}{Math.Abs(d)}";
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = $"Clínica {marca}", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var prof = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia Rocha", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        return new Cenario(c, dono, prof.Id);
    }

    private static async Task<long> ConsultaAsync(Cenario c, int inicioMin, EstadoConsulta estado, string? telefone = null)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        var agora = DateTime.UtcNow;
        var pac = new Paciente { ClinicaId = c.Clinica.Id, Nome = $"Paciente {Guid.NewGuid():N}"[..20], Telefone = telefone, CriadoEm = agora, AtualizadoEm = agora };
        db.Pacientes.Add(pac);
        await db.SaveChangesAsync();
        var inicio = agora.AddMinutes(inicioMin);
        var cons = new Consulta
        {
            ClinicaId = c.Clinica.Id, ProfissionalId = c.Prof, PacienteId = pac.Id, Inicio = inicio, Fim = inicio.AddMinutes(15), Estado = estado,
            ChegouEm = estado is EstadoConsulta.Aguardando or EstadoConsulta.EmAtendimento ? agora.AddMinutes(-5) : null,
            ChamadoEm = estado == EstadoConsulta.EmAtendimento ? agora.AddMinutes(-2) : null, CriadoEm = agora, AtualizadoEm = agora
        };
        db.Consultas.Add(cons);
        await db.SaveChangesAsync();
        return cons.Id;
    }

    private static async Task<Acoes> AcoesAsync(HttpClient quem, long id) =>
        (await quem.GetFromJsonAsync<Detalhe>($"/api/consultas/{id}"))!.Acoes;

    [Fact]
    public async Task CADA_SITUACAO_OFERECE_SO_O_QUE_PASSA()
    {
        var c = await PreparaAsync("AcoesSituacao");
        // Agendada mais tarde, hoje: confirmar, chegou, remarcar, cancelar; falta e atendida ainda não.
        var futura = await AcoesAsync(c.Dono, await ConsultaAsync(c, 40, EstadoConsulta.Agendada));
        Assert.True(futura.Confirmar && futura.Chegou && futura.Remarcar && futura.Cancelar);
        Assert.False(futura.Faltou || futura.Atendida || futura.Chamar || futura.MarcarDeNovo);

        // Confirmada que já passou do horário: falta e atendida passam; confirmar não.
        var passou = await AcoesAsync(c.Dono, await ConsultaAsync(c, -40, EstadoConsulta.Confirmada));
        Assert.True(passou.Faltou && passou.Atendida && passou.Remarcar);
        Assert.False(passou.Confirmar);

        // Na sala: chamar, desfazer a chegada, encerrar; nada de remarcar ou falta.
        var naSala = await AcoesAsync(c.Dono, await ConsultaAsync(c, -10, EstadoConsulta.Aguardando));
        Assert.True(naSala.Chamar && naSala.DesfazerChegada && naSala.Encerrar);
        Assert.False(naSala.Remarcar || naSala.Faltou || naSala.Cancelar);

        // Em atendimento: só encerrar.
        var atendendo = await AcoesAsync(c.Dono, await ConsultaAsync(c, -70, EstadoConsulta.EmAtendimento));
        Assert.Equal(new Acoes(false, false, false, false, false, true, false, false, false, false, false), atendendo);

        // Faltou: marcar de novo.
        var faltou = await AcoesAsync(c.Dono, await ConsultaAsync(c, -100, EstadoConsulta.Faltou));
        Assert.True(faltou.MarcarDeNovo);
        Assert.False(faltou.Remarcar || faltou.Cancelar);

        // Pedido do portal: aprovar ou recusar (cancelar).
        var pedido = await AcoesAsync(c.Dono, await ConsultaAsync(c, 130, EstadoConsulta.Solicitada));
        Assert.True(pedido.Aprovar && pedido.Cancelar);
        Assert.False(pedido.Remarcar);

        // Outro dia: chegou não aparece.
        var amanha = await AcoesAsync(c.Dono, await ConsultaAsync(c, 26 * 60, EstadoConsulta.Agendada));
        Assert.False(amanha.Chegou);
    }

    [Fact]
    public async Task MEDICO_DE_OUTRA_AGENDA_NAO_RECEBE_ACAO_NEM_CONVERSA()
    {
        var c = await PreparaAsync("AcoesMedico");
        var id = await ConsultaAsync(c, -10, EstadoConsulta.Aguardando, telefone: "5584911112222");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            var conexao = new Conexao
            {
                ClinicaId = c.Clinica.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado
            };
            db.Conexoes.Add(conexao);
            await db.SaveChangesAsync();
            db.Conversas.Add(new Conversa
            {
                ClinicaId = c.Clinica.Id, ConexaoId = conexao.Id, Telefone = "5584911112222", TelefoneChave = "5584911112222",
                UltimaMensagemEm = DateTime.UtcNow, CriadoEm = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var dono = (await c.Dono.GetFromJsonAsync<Detalhe>($"/api/consultas/{id}"))!;
        Assert.NotNull(dono.ConversaId);

        var medico = await api.ComoAsync(c.Clinica.Medico.Email);
        var visto = (await medico.GetFromJsonAsync<Detalhe>($"/api/consultas/{id}"))!;
        Assert.Equal(new Acoes(false, false, false, false, false, false, false, false, false, false, false), visto.Acoes);
        Assert.Null(visto.ConversaId);
    }
}
