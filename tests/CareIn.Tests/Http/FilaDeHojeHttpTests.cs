using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>===================== INÍCIO: QUEM PRECISA DE VOCÊ HOJE =====================
///
/// Pedido do Muse (2026-12-19, revisão completa, item 3): o Início dizia "Ninguém precisa de você
/// hoje" com gente na sala e em atendimento. Agora quem está na sala, em atendimento e os
/// atendimentos esquecidos de outros dias precisam da recepção; e cada consulta diz se já passou,
/// para a tela começar da próxima.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class FilaDeHojeHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Item(long ConsultaId, string Situacao, string? Detalhe, bool PrecisaAgir, bool Passou, string? Acao);
    private sealed record Fila(string Data, List<Item> Itens, List<Item>? Esquecidos);
    private sealed record Prof(long Id);

    private async Task<(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof)> PreparaAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var d = 12 - DateTime.UtcNow.Hour;
        var fuso = d == 0 ? "Etc/GMT" : $"Etc/GMT{(d > 0 ? "-" : "+")}{Math.Abs(d)}";
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = $"Clínica {marca}", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var prof = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia Rocha", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        return (c, dono, prof.Id);
    }

    private static async Task<long> ConsultaAsync(long clinica, long prof, int inicioMin, EstadoConsulta estado)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinica });
        var agora = DateTime.UtcNow;
        var pac = new Paciente { ClinicaId = clinica, Nome = $"P {Guid.NewGuid():N}"[..12], CriadoEm = agora, AtualizadoEm = agora };
        db.Pacientes.Add(pac);
        await db.SaveChangesAsync();
        var inicio = agora.AddMinutes(inicioMin);
        var c = new Consulta
        {
            ClinicaId = clinica, ProfissionalId = prof, PacienteId = pac.Id, Inicio = inicio, Fim = inicio.AddMinutes(20), Estado = estado,
            ChegouEm = estado is EstadoConsulta.Aguardando or EstadoConsulta.EmAtendimento ? inicio : null,
            ChamadoEm = estado == EstadoConsulta.EmAtendimento ? inicio : null, CriadoEm = agora, AtualizadoEm = agora
        };
        db.Consultas.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    [Fact]
    public async Task NA_SALA_EM_ATENDIMENTO_E_ESQUECIDOS_PRECISAM_DE_VOCE_E_O_PASSADO_VEM_MARCADO()
    {
        var (c, dono, prof) = await PreparaAsync("FilaHoje");
        var passou = await ConsultaAsync(c.Id, prof, -100, EstadoConsulta.Atendida);
        var naSala = await ConsultaAsync(c.Id, prof, -10, EstadoConsulta.Aguardando);
        var atendendo = await ConsultaAsync(c.Id, prof, -50, EstadoConsulta.EmAtendimento);
        var depois = await ConsultaAsync(c.Id, prof, 40, EstadoConsulta.Confirmada);
        // Atendida antes da hora marcada: já se resolveu, vai para "Já passaram".
        var atendidaCedo = await ConsultaAsync(c.Id, prof, 70, EstadoConsulta.Atendida);
        var ontem = await ConsultaAsync(c.Id, prof, -26 * 60, EstadoConsulta.EmAtendimento);

        // Outra clínica com esquecido: nunca aparece aqui.
        var (outra, _, profOutra) = await PreparaAsync("FilaHojeOutra");
        var deOutra = await ConsultaAsync(outra.Id, profOutra, -26 * 60, EstadoConsulta.Aguardando);

        var fila = (await dono.GetFromJsonAsync<Fila>("/api/painel/fila-do-dia"))!;
        Assert.True(fila.Itens.Single(i => i.ConsultaId == naSala).PrecisaAgir);
        Assert.True(fila.Itens.Single(i => i.ConsultaId == atendendo).PrecisaAgir);
        Assert.True(fila.Itens.Single(i => i.ConsultaId == passou).Passou);
        Assert.False(fila.Itens.Single(i => i.ConsultaId == passou).PrecisaAgir);
        Assert.False(fila.Itens.Single(i => i.ConsultaId == depois).Passou);
        Assert.True(fila.Itens.Single(i => i.ConsultaId == atendidaCedo).Passou);

        var esquecido = Assert.Single(fila.Esquecidos!);
        Assert.Equal(ontem, esquecido.ConsultaId);
        Assert.True(esquecido.PrecisaAgir);
        Assert.Equal("em_atendimento", esquecido.Situacao);
        Assert.StartsWith("De ", esquecido.Detalhe);
        Assert.DoesNotContain(fila.Esquecidos!, i => i.ConsultaId == deOutra);

        // Fila de outro dia: sem esquecidos (eles são de hoje para trás).
        var amanha = DateOnly.Parse(fila.Data).AddDays(1).ToString("yyyy-MM-dd");
        Assert.Null((await dono.GetFromJsonAsync<Fila>($"/api/painel/fila-do-dia?data={amanha}"))!.Esquecidos);
    }

    [Fact]
    public async Task CADA_ITEM_TRAZ_A_ACAO_DE_UM_TOQUE_PERMITIDA_PELAS_REGRAS()
    {
        var (c, dono, prof) = await PreparaAsync("FilaAcao");
        var aChegar = await ConsultaAsync(c.Id, prof, 10, EstadoConsulta.Confirmada);
        var maisTarde = await ConsultaAsync(c.Id, prof, 120, EstadoConsulta.Agendada);
        var confirmadaTarde = await ConsultaAsync(c.Id, prof, 150, EstadoConsulta.Confirmada);
        var naSala = await ConsultaAsync(c.Id, prof, -15, EstadoConsulta.Aguardando);
        var atendendo = await ConsultaAsync(c.Id, prof, -40, EstadoConsulta.EmAtendimento);
        var atendida = await ConsultaAsync(c.Id, prof, -90, EstadoConsulta.Atendida);
        var ontem = await ConsultaAsync(c.Id, prof, -26 * 60, EstadoConsulta.Aguardando);

        var fila = (await dono.GetFromJsonAsync<Fila>("/api/painel/fila-do-dia"))!;
        string? Acao(long id) => fila.Itens.Single(i => i.ConsultaId == id).Acao;
        Assert.Equal("chegou", Acao(aChegar));
        Assert.Equal("confirmar", Acao(maisTarde));
        Assert.Null(Acao(confirmadaTarde));
        Assert.Equal("chamar", Acao(naSala));
        Assert.Equal("encerrar", Acao(atendendo));
        Assert.Null(Acao(atendida));
        Assert.Equal("chamar", fila.Esquecidos!.Single(i => i.ConsultaId == ontem).Acao);
    }
}
