using System.Net;
using System.Net.Http.Json;
using System.Text;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 3, BLOCO 5: O PAINEL DA RECEPÇÃO =====================
///
/// A fila do dia separa quem confirmou, quem não respondeu e quem cancelou — e a recepção age só em
/// quem precisa. As métricas contam confirmações, cancelamentos, vagas reaproveitadas e faltas.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class PainelHttpTests(ApiComWhatsappDeTeste api) : IClassFixture<ApiComWhatsappDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Pac(long Id);
    private sealed record Consulta(long Id, string Inicio);
    private sealed record Item(long ConsultaId, string Inicio, string Paciente, string Estado, string Situacao, string? Detalhe, bool PrecisaAgir);
    private sealed record Contagem(string Situacao, int Quantidade);
    private sealed record Fila(string Data, List<Contagem> Resumo, List<Item> Itens);
    private sealed record Metricas(string De, string Ate, int Consultas, int Confirmacoes, int ConfirmacoesPeloPaciente,
        int? TaxaDeConfirmacao, int Cancelamentos, int CancelamentosPeloPaciente, int Remarcacoes, int Atendidas, int Faltas,
        int? TaxaDeFalta, int VagasAbertas, int VagasReaproveitadas, int LembretesEnviados, int LembretesNaoSairam);

    private static readonly DateOnly DiaD = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(7);
    private static readonly string Dia = DiaD.ToString("yyyy-MM-dd");

    private sealed record Cenario(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof, Conexao Qr, Dictionary<string, long> Ids);

    /// <summary>Sete consultas no mesmo dia, cada uma num pé diferente.</summary>
    private async Task<Cenario> DiaCheioAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "18:00" })
        })).EnsureSuccessStatusCode();
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = $"Clínica {marca}", fusoHorario = "America/Fortaleza" })).EnsureSuccessStatusCode();
        var qr = new Conexao
        {
            ClinicaId = c.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}",
            Status = StatusConexao.Conectado
        };
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.Conexoes.Add(qr);
            await db.SaveChangesAsync();
        }
        (await dono.PutAsJsonAsync("/api/lembretes/configuracao", new
        {
            ativo = true, vesperaAtivo = true, duasHorasAtivo = true, conexaoId = (long?)null, modeloVesperaId = (long?)null,
            modeloDuasHorasId = (long?)null, janelaInicio = "08:00", janelaFim = "20:00"
        })).EnsureSuccessStatusCode();

        var ids = new Dictionary<string, long>();
        var pessoas = new (string Chave, string Nome, string Fone, string Hora)[]
        {
            ("confirmou", "Ana Confirma", "(84) 98111-0001", "08:00"), ("calado", "Beto Calado", "(84) 98111-0002", "08:30"),
            ("cancelou", "Cris Cancela", "(84) 98111-0003", "09:00"), ("semfone", "Davi Semfone", "", "09:30"),
            ("pendente", "Eva Pendente", "(84) 98111-0005", "10:00"), ("ambigua", "Fábio Dúvida", "(84) 98111-0006", "10:30"),
            ("remarcou", "Gil Remarca", "(84) 98111-0007", "15:00")
        };
        foreach (var x in pessoas)
        {
            var pac = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome = x.Nome, telefone = x.Fone })).Content.ReadFromJsonAsync<Pac>())!;
            var r = await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = p.Id, pacienteId = pac.Id, inicio = $"{Dia}T{x.Hora}" });
            r.EnsureSuccessStatusCode();
            ids[x.Chave] = (await r.Content.ReadFromJsonAsync<Consulta>())!.Id;
        }

        // O lembrete da véspera "vence" para quem deve recebê-lo agora (Eva espera o dela).
        var vencem = new[] { ids["confirmou"], ids["calado"], ids["semfone"], ids["ambigua"] };
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
            await db.Lembretes.Where(l => vencem.Contains(l.ConsultaId) && l.Tipo == TipoLembrete.D1)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ProximaTentativaEm, DateTime.UtcNow.AddMinutes(-1)));
        await api.RodarLembretesAsync(c.Id);

        var cen = new Cenario(c, dono, p.Id, qr, ids);
        await EscreverAsync(cen, "5584981110001", "1");
        await EscreverAsync(cen, "5584981110006", "posso levar meu filho?");
        await api.RodarRespostasAsync(c.Id);
        (await dono.PostAsJsonAsync($"/api/consultas/{ids["cancelou"]}/estado", new { estado = "cancelada" })).EnsureSuccessStatusCode();
        var rem = await dono.PostAsJsonAsync($"/api/consultas/{ids["remarcou"]}/remarcar", new { inicio = $"{Dia}T16:00" });
        rem.EnsureSuccessStatusCode();
        ids["remarcada"] = (await rem.Content.ReadFromJsonAsync<Consulta>())!.Id;
        return cen;
    }

    private async Task EscreverAsync(Cenario c, string digitos, string texto)
    {
        var payload = PayloadEvolution.Mensagem(c.Qr.InstanceName, $"{digitos}@s.whatsapp.net", "R-" + Guid.NewGuid().ToString("N"), texto,
            timestamp: DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);
        var pedido = new HttpRequestMessage(HttpMethod.Post, "/api/webhook/evolution")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        pedido.Headers.Add("X-CareIn-Segredo", ApiDeTeste.SegredoEvolution);
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().SendAsync(pedido)).StatusCode);
    }

    [Fact]
    public async Task FILA_DO_DIA_SEPARA_QUEM_CONFIRMOU_QUEM_NAO_RESPONDEU_E_QUEM_CANCELOU()
    {
        var c = await DiaCheioAsync("PainelFila");
        var fila = (await c.Dono.GetFromJsonAsync<Fila>($"/api/painel/fila-do-dia?data={Dia}"))!;
        Item De(string chave) => fila.Itens.Single(i => i.ConsultaId == c.Ids[chave]);

        Assert.Equal(8, fila.Itens.Count);
        Assert.Equal(fila.Itens.OrderBy(i => i.Inicio).Select(i => i.ConsultaId), fila.Itens.Select(i => i.ConsultaId));

        Assert.Equal("confirmou", De("confirmou").Situacao);
        Assert.StartsWith("pelo WhatsApp", De("confirmou").Detalhe);
        Assert.False(De("confirmou").PrecisaAgir);

        Assert.Equal("nao_respondeu", De("calado").Situacao);
        Assert.Contains("véspera", De("calado").Detalhe);
        Assert.True(De("calado").PrecisaAgir);

        Assert.Equal("nao_respondeu", De("ambigua").Situacao);
        Assert.Contains("veja a conversa", De("ambigua").Detalhe);

        Assert.Equal("cancelou", De("cancelou").Situacao);
        Assert.StartsWith("pela recepção", De("cancelou").Detalhe);

        Assert.Equal("sem_lembrete", De("semfone").Situacao);
        Assert.Contains("WhatsApp", De("semfone").Detalhe);
        Assert.True(De("semfone").PrecisaAgir);

        Assert.Equal("aguardando_lembrete", De("pendente").Situacao);
        Assert.False(De("pendente").PrecisaAgir);

        Assert.Equal("remarcou", De("remarcou").Situacao);
        Assert.StartsWith($"para {DiaD:dd/MM} às 16:00", De("remarcou").Detalhe);
        Assert.Equal("aguardando_lembrete", De("remarcada").Situacao);

        Assert.Equal(2, fila.Resumo.Single(r => r.Situacao == "nao_respondeu").Quantidade);
        Assert.Equal("nao_respondeu", fila.Resumo[0].Situacao);
    }

    [Fact]
    public async Task LEMBRETE_COM_HORA_JA_PASSADA_NAO_DIZ_QUE_AINDA_VAI_SAIR()
    {
        var c = await DiaCheioAsync("PainelAtraso");
        async Task<Item> EvaComLembreteEm(DateTime quando)
        {
            await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
                await db.Lembretes.Where(l => l.ConsultaId == c.Ids["pendente"] && l.Tipo == TipoLembrete.D1)
                    .ExecuteUpdateAsync(s => s.SetProperty(l => l.ProximaTentativaEm, quando));
            var fila = (await c.Dono.GetFromJsonAsync<Fila>($"/api/painel/fila-do-dia?data={Dia}"))!;
            return fila.Itens.Single(i => i.ConsultaId == c.Ids["pendente"]);
        }

        // Venceu agora há pouco: a rodada ainda está a caminho.
        Assert.Equal("aguardando_lembrete", (await EvaComLembreteEm(DateTime.UtcNow.AddMinutes(-1))).Situacao);

        var atrasada = await EvaComLembreteEm(DateTime.UtcNow.AddHours(-2));
        Assert.Equal("sem_lembrete", atrasada.Situacao);
        Assert.StartsWith("O lembrete era para sair", atrasada.Detalhe);
        Assert.EndsWith("ainda não saiu.", atrasada.Detalhe);
        Assert.True(atrasada.PrecisaAgir);
    }

    [Fact]
    public async Task METRICAS_CONTAM_CONFIRMACOES_CANCELAMENTOS_REMARCACOES_FALTAS_E_VAGAS()
    {
        var c = await DiaCheioAsync("PainelMetricas");
        var m = (await c.Dono.GetFromJsonAsync<Metricas>($"/api/painel/metricas?de={Dia}&ate={Dia}"))!;
        Assert.Equal(7, m.Consultas); // a remarcada conta uma vez só (vale a nova)
        Assert.Equal((1, 1, 14), (m.Confirmacoes, m.ConfirmacoesPeloPaciente, m.TaxaDeConfirmacao));
        Assert.Equal((1, 0, 1), (m.Cancelamentos, m.CancelamentosPeloPaciente, m.Remarcacoes));
        Assert.Equal((3, 1), (m.LembretesEnviados, m.LembretesNaoSairam));
        Assert.Null(m.TaxaDeFalta);

        // Ontem: uma atendida, uma falta e uma vaga reaproveitada.
        var ontem = DiaD.AddDays(-8);
        var ontemUtc = new DateTime(ontem.Year, ontem.Month, ontem.Day, 12, 0, 0, DateTimeKind.Utc);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            var pac = await db.Pacientes.Select(x => x.Id).FirstAsync();
            var feitas = new List<CareIn.Core.Entidades.Consulta>();
            foreach (var (h, estado) in new[] { (0, EstadoConsulta.Atendida), (1, EstadoConsulta.Faltou), (2, EstadoConsulta.Cancelada), (3, EstadoConsulta.Atendida) })
            {
                var x = new CareIn.Core.Entidades.Consulta
                {
                    ClinicaId = c.Clinica.Id, ProfissionalId = c.Prof, PacienteId = pac, Inicio = ontemUtc.AddHours(h),
                    Fim = ontemUtc.AddHours(h).AddMinutes(30), Estado = estado, CriadoEm = ontemUtc.AddDays(-3), AtualizadoEm = ontemUtc
                };
                db.Consultas.Add(x);
                feitas.Add(x);
            }
            await db.SaveChangesAsync();
            db.Vagas.Add(new Vaga
            {
                ClinicaId = c.Clinica.Id, ConsultaOrigemId = feitas[2].Id, ProfissionalId = c.Prof, Inicio = feitas[2].Inicio, Fim = feitas[2].Fim,
                Estado = EstadoVaga.Preenchida, ConsultaId = feitas[3].Id, CriadoEm = ontemUtc.AddDays(-1), AtualizadoEm = ontemUtc.AddDays(-1)
            });
            await db.SaveChangesAsync();
        }
        var d = ontem.ToString("yyyy-MM-dd");
        var o = (await c.Dono.GetFromJsonAsync<Metricas>($"/api/painel/metricas?de={d}&ate={d}"))!;
        Assert.Equal((2, 1, 33), (o.Atendidas, o.Faltas, o.TaxaDeFalta));
        Assert.Equal((1, 1), (o.VagasAbertas, o.VagasReaproveitadas));

        // Sem período: os últimos 30 dias até hoje.
        var padrao = (await c.Dono.GetFromJsonAsync<Metricas>("/api/painel/metricas"))!;
        Assert.Equal(DateOnly.Parse(padrao.Ate).AddDays(-29), DateOnly.Parse(padrao.De));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Dono.GetAsync($"/api/painel/metricas?de={Dia}&ate={d}")).StatusCode);
    }

    [Fact]
    public async Task OUTRA_CLINICA_NAO_VE_A_FILA_NEM_AS_METRICAS()
    {
        var a = await DiaCheioAsync("PainelIsoA");
        var b = await Semente.ClinicaAsync("PainelIsoB");
        var donoB = await api.ComoAsync(b.Dono.Email);
        Assert.Empty((await donoB.GetFromJsonAsync<Fila>($"/api/painel/fila-do-dia?data={Dia}"))!.Itens);
        Assert.Equal(0, (await donoB.GetFromJsonAsync<Metricas>($"/api/painel/metricas?de={Dia}&ate={Dia}"))!.Consultas);
        Assert.Equal(8, (await a.Dono.GetFromJsonAsync<Fila>($"/api/painel/fila-do-dia?data={Dia}"))!.Itens.Count);
    }
}
