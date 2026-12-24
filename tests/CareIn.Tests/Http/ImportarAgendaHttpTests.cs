using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== IMPLANTAÇÃO, ETAPA 4: IMPORTAR A AGENDA JÁ MARCADA =====================
/// Erro ou conflito sem decisão e nada é gravado; repetir não duplica; os lembretes ficam parados até o dono
/// conferir; desfazer tira só a consulta em que ninguém mexeu.
/// =============================================================================================</summary>
[Collection("banco")]
public sealed class ImportarAgendaHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Id1(long Id);
    private sealed record Cenario(Semente.ClinicaSemeada C, HttpClient Dono, long Marina, long Rui);

    private const string Rota = "/api/agenda-importada";
    private static readonly DateOnly Dia = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(7);
    private static string Data(int mais = 0) => Dia.AddDays(mais).ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
    private static string Iso(int mais = 0) => Dia.AddDays(mais).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Dois profissionais, das 8h ao meio-dia todos os dias.</summary>
    private async Task<Cenario> CenarioAsync()
    {
        var c = await Semente.ClinicaAsync("Agenda");
        var dono = await api.ComoAsync(c.Dono.Email);
        async Task<long> Quem(string nome)
        {
            var id = (await Ler<Id1>(await dono.PostAsJsonAsync("/api/profissionais", new { nome, duracaoPadraoMinutos = 30 }))).Id;
            (await dono.PutAsJsonAsync($"/api/profissionais/{id}/grade", new { turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "12:00" }) })).EnsureSuccessStatusCode();
            return id;
        }
        return new(c, dono, await Quem("Dra. Marina Teles"), await Quem("Dr. Rui Paz"));
    }

    private static async Task<T> Ler<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task RecusaAsync(HttpResponseMessage r, HttpStatusCode esperado, string trecho)
    {
        var texto = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {texto}");
        Assert.Contains(trecho, System.Text.Json.JsonDocument.Parse(texto).RootElement.GetProperty("erro").GetString());
    }

    private static async Task<ConferenciaDeAgenda> LerTextoAsync(HttpClient dono, string texto) =>
        await Ler<ConferenciaDeAgenda>(await dono.PostAsync($"{Rota}/ler", new MultipartFormDataContent { { new StringContent(texto), "texto" }, { new StringContent("84"), "dddPadrao" } }));
    private static PedidoDeAgenda Pedido(IEnumerable<LinhaAgenda> linhas, string? regra = "todos", bool confirmo = true) => new([.. linhas], "84", regra, confirmo, "agenda.xlsx");
    private static Task<HttpResponseMessage> ImportarAsync(HttpClient dono, PedidoDeAgenda p) => dono.PostAsJsonAsync($"{Rota}/importar", p);
    private static async Task<ConferenciaDeAgenda> ConferirAsync(HttpClient dono, params LinhaAgenda[] linhas) =>
        await Ler<ConferenciaDeAgenda>(await dono.PostAsJsonAsync($"{Rota}/conferir", Pedido(linhas)));
    private static LinhaAgenda Linha(string paciente, string hora, string fone = "84988880001", int dia = 0, string prof = "Marina") => new(paciente, fone, Data(dia), hora, prof);

    private static async Task<T> NoBancoAsync<T>(Func<CareInDbContext, Task<T>> f)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        return await f(db);
    }
    private static Task<List<Consulta>> ConsultasAsync(long clinica) =>
        NoBancoAsync(db => db.Consultas.IgnoreQueryFilters().AsNoTracking().Where(c => c.ClinicaId == clinica).OrderBy(c => c.Id).ToListAsync());
    private static Task<List<Paciente>> PacientesAsync(long clinica) =>
        NoBancoAsync(db => db.Pacientes.IgnoreQueryFilters().AsNoTracking().Where(c => c.ClinicaId == clinica).OrderBy(c => c.Id).ToListAsync());
    private static Task<List<Lembrete>> LembretesAsync(long clinica) =>
        NoBancoAsync(db => db.Lembretes.IgnoreQueryFilters().AsNoTracking().Where(c => c.ClinicaId == clinica).OrderBy(c => c.Id).ToListAsync());

    // ==================================================================== ler e gravar
    [Fact]
    public async Task PLANILHA_VIRA_CONSULTA_NA_AGENDA_E_REPETIR_NAO_DUPLICA()
    {
        var x = await CenarioAsync();
        var antes = (await PacientesAsync(x.C.Id)).Count;
        await Ler<Id1>(await x.Dono.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Avaliação", duracaoMinutos = 45 }));
        var texto = "Paciente;Telefone;Data;Horário;Dentista;Procedimento;Duração;Observação\n" +
                    $"ana  lima;98888-7777;{Data()};8h;Dra. Marina;avaliacao;;tem alergia\n" +
                    $"Ana Lima;;{Data(1)};09:00;marina teles;Clareamento;60;\n" +
                    $"Beto Reis;(84) 97777-6666;{Data()};08:00;Rui;;;\n" +
                    $"Beto Reis;(84) 97777-6666;{Data()};08:00;Rui;;;\n" +
                    "Caio Passado;(84) 97777-5555;10/01/2020;08:00;Rui;;;\n";
        var r = await LerTextoAsync(x.Dono, texto);
        Assert.Equal((3, 0, 1, 1, 0), (r.Novas, r.ParaDecidir, r.Repetidas, r.Passadas, r.ComErro));
        Assert.Equal(2, r.PacientesNovos);
        Assert.Equal((Iso(), Iso(1)), (r.PrimeiroDia, r.UltimoDia));
        Assert.Equal(["Observação"], r.ColunasIgnoradas);   // pode ter dado de saúde
        Assert.Equal(new NomeSemPar("Clareamento", 1), Assert.Single(r.TiposSemPar));
        Assert.Empty(await ConsultasAsync(x.C.Id));          // ler não grava

        var pedido = Pedido(r.Linhas.Select(l => l.Linha));
        var g = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, pedido));
        Assert.Equal((3, 2), (g.Consultas, g.Pacientes));
        var consultas = await ConsultasAsync(x.C.Id);
        Assert.Equal([45, 60, 30], consultas.Select(c => (int)(c.Fim - c.Inicio).TotalMinutes));
        Assert.Equal([x.Marina, x.Marina, x.Rui], consultas.Select(c => c.ProfissionalId));
        Assert.Equal(consultas[0].PacienteId, consultas[1].PacienteId);   // a mesma Ana, com e sem telefone
        Assert.Equal([null, "Na planilha: Clareamento", null], consultas.Select(c => c.Observacao));
        Assert.All(consultas, c => Assert.Equal((EstadoConsulta.Agendada, false, g.ImportacaoId), (c.Estado, c.Encaixe, c.ImportacaoAgendaId)));
        Assert.Equal(antes + 2, (await PacientesAsync(x.C.Id)).Count);

        var denovo = await LerTextoAsync(x.Dono, texto);
        Assert.Equal((0, 4, 0), (denovo.Novas, denovo.JaNaAgenda, denovo.ComErro));
        var outra = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, pedido));
        Assert.Equal((null, 0, 4), (outra.ImportacaoId, outra.Consultas, outra.JaNaAgenda));
        Assert.Equal(3, (await ConsultasAsync(x.C.Id)).Count);

        // A consulta importada não faz as vezes da consulta de teste, e o passo só fecha quando o dono confere.
        var passos = (await x.Dono.GetFromJsonAsync<GuiaDaImplantacao>("/api/implantacao/guia"))!.Passos;
        Assert.False(passos.Single(p => p.Codigo == "consulta_teste").Feito);
        Assert.False(passos.Single(p => p.Codigo == "agenda_marcada").Feito);
        Assert.Equal("Falta conferir", passos.Single(p => p.Codigo == "agenda_marcada").Pendencia);
    }

    [Fact]
    public async Task UMA_LINHA_COM_ERRO_E_NADA_E_GRAVADO()
    {
        var x = await CenarioAsync();
        LinhaAgenda[] linhas =
        [
            Linha("Ana Certa", "08:00"), Linha("", "08:30"), Linha("Fone Ruim", "09:00", "(20) 98888-7777"), new("Data Ruim", "84977770001", "31/02/2030", "09:00", "Rui"),
            Linha("Hora Ruim", "25:00"), Linha("Quem", "10:00", prof: "Dr. Zeca"), Linha("Longe", "10:00", dia: 900), Linha("Dura", "11:00") with { Duracao = "muito" }
        ];
        var r = await ConferirAsync(x.Dono, linhas);
        Assert.Equal((1, 7), (r.Novas, r.ComErro));
        Assert.Equal(["paciente", "telefone", "data", "hora", "profissional", "data", "duracao"], r.Linhas.Skip(1).Select(l => Assert.Single(l.Erros).Key));
        Assert.Equal(new NomeSemPar("Dr. Zeca", 1), Assert.Single(r.ProfissionaisSemPar));
        var pacientes = (await PacientesAsync(x.C.Id)).Count;
        await RecusaAsync(await ImportarAsync(x.Dono, Pedido(linhas)), HttpStatusCode.BadRequest, "Nada foi gravado");
        Assert.Empty(await ConsultasAsync(x.C.Id));
        Assert.Equal(pacientes, (await PacientesAsync(x.C.Id)).Count);
        Assert.Empty((await x.Dono.GetFromJsonAsync<TelaDeAgenda>(Rota))!.Importacoes);

        // Escolher quem é o "Dr. Zeca" resolve a linha; desmarcar as outras também.
        var g = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, Pedido(linhas.Select((l, i) => i == 5 ? l with { ProfissionalId = x.Rui } : l with { Incluir = i == 0 }))));
        Assert.Equal(2, g.Consultas);
        await RecusaAsync(await ImportarAsync(x.Dono, Pedido([Linha("Eva Nova", "11:00", "84966660001")], regra: null)), HttpStatusCode.BadRequest, "pacientes novos");
        await RecusaAsync(await ImportarAsync(x.Dono, Pedido([Linha("Eva Nova", "11:00", "84966660001")], confirmo: false)), HttpStatusCode.BadRequest, "Confirme");
    }

    [Fact]
    public async Task CONFLITO_DE_HORARIO_E_BARRADO_ATE_ALGUEM_DECIDIR()
    {
        var x = await CenarioAsync();
        (await x.Dono.PostAsJsonAsync("/api/consultas", new { profissionalId = x.Marina, paciente = new { nome = "Quem Chegou Antes", telefone = "84911110000" }, inicio = $"{Iso()}T09:00", forcarEncaixe = false })).EnsureSuccessStatusCode();
        LinhaAgenda[] linhas =
        [
            Linha("Ocupado Um", "09:15", "84988880001"), Linha("Fora Hora", "14:00", "84988880002"), Linha("Livre Dez", "10:00", "84988880003"),
            Linha("Junto Dez", "10:15", "84988880004"), Linha("Livre Dez", "10:20", "84988880003"), Linha("Outro Prof", "10:00", "84988880005", prof: "Rui")
        ];
        var r = await ConferirAsync(x.Dono, linhas);
        Assert.Equal(["para_decidir", "para_decidir", "nova", "para_decidir", "com_erro", "nova"], r.Linhas.Select(l => l.Situacao));
        Assert.Contains("Quem Chegou Antes", Assert.Single(r.Linhas[0].Conflitos));
        Assert.Contains("Fora do horário", Assert.Single(r.Linhas[1].Conflitos));
        Assert.Contains("na linha 3", Assert.Single(r.Linhas[3].Conflitos));
        Assert.Contains("Este paciente já tem consulta", r.Linhas[4].Erros["hora"]);   // o clique repetido não vira encaixe

        linhas = [.. linhas.Where((_, i) => i != 4)];
        await RecusaAsync(await ImportarAsync(x.Dono, Pedido(linhas)), HttpStatusCode.BadRequest, "conflito para decidir");
        Assert.Single(await ConsultasAsync(x.C.Id));
        var g = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, Pedido(linhas.Select(l => l with { Aceitar = true }))));
        Assert.Equal(5, g.Consultas);
        Assert.Equal([true, true, false, true, false], (await ConsultasAsync(x.C.Id)).Skip(1).Select(c => c.Encaixe));
    }

    [Fact]
    public async Task PACIENTE_QUE_JA_EXISTE_E_REAPROVEITADO_E_O_PARECIDO_E_PERGUNTADO()
    {
        var x = await CenarioAsync();
        var maria = (await Ler<Id1>(await x.Dono.PostAsJsonAsync("/api/pacientes", new { nome = "María Lima", telefone = "84988880001" }))).Id;
        var r = await ConferirAsync(x.Dono, Linha("maria lima", "08:00"), Linha("Maria de Lima", "09:00"), Linha("Maria Lima", "10:00", "84977770000"),
            Linha("Maria Lima", "11:00") with { Telefone = null });
        Assert.Equal([false, true, true, false], r.Linhas.Select(l => l.PacienteNovo));
        Assert.Contains("telefones diferentes", r.Linhas[3].Erros["paciente"]);   // qual das duas?
        Assert.All(r.Linhas.Skip(1).Take(2), l => Assert.Equal(maria, l.Parecido!.Id));
        var g = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, Pedido([Linha("Maria de Lima", "09:00") with { PacienteId = maria }], regra: null)));
        Assert.Equal((1, 0), (g.Consultas, g.Pacientes));
        Assert.Equal(maria, Assert.Single(await ConsultasAsync(x.C.Id)).PacienteId);
    }

    // ==================================================================== lembretes
    [Fact]
    public async Task LEMBRETES_PARADOS_ATE_O_DONO_CONFERIR_E_NADA_E_ENVIADO()
    {
        var x = await CenarioAsync();
        var bia = (await Ler<Id1>(await x.Dono.PostAsJsonAsync("/api/pacientes", new { nome = "Bia Sem Autorizar", telefone = "84988880002" }))).Id;
        await NoBancoAsync(db => db.Pacientes.IgnoreQueryFilters().Where(p => p.Id == bia).ExecuteUpdateAsync(s => s.SetProperty(p => p.AutorizacaoLembrete, AutorizacaoLembrete.SemAutorizacao)));
        var g = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, Pedido([Linha("Ana Nova", "10:00"), Linha("Bia Sem Autorizar", "11:00", "84988880002")])));
        var consultas = await ConsultasAsync(x.C.Id);
        async Task<List<(EstadoLembrete, string?)>> De(int i) => (await LembretesAsync(x.C.Id)).Where(l => l.ConsultaId == consultas[i].Id).Select(l => (l.Estado, l.Motivo)).ToList();
        Assert.Equal(2, (await De(0)).Count);
        Assert.All(await De(0), l => Assert.Equal((EstadoLembrete.Descartado, ImportacaoAgenda.LembreteParado), l));
        Assert.False(await NoBancoAsync(db => db.Mensagens.IgnoreQueryFilters().AnyAsync(m => m.ClinicaId == x.C.Id)));

        // Autorizar o paciente não fura a conferência do dono.
        (await x.Dono.PostAsJsonAsync($"/api/pacientes/{bia}/autorizacao-lembrete", new { como = "No balcão" })).EnsureSuccessStatusCode();
        Assert.All(await De(1), l => Assert.Equal((EstadoLembrete.Descartado, ImportacaoAgenda.LembreteParado), l));

        var tela = (await x.Dono.GetFromJsonAsync<TelaDeAgenda>(Rota))!;
        Assert.Equal("aguardando", Assert.Single(tela.Importacoes).Situacao);
        var v = (await x.Dono.GetFromJsonAsync<AgendaParaConferir>($"{Rota}/importacoes/{g.ImportacaoId}"))!;
        Assert.Equal((2, 2, false), (v.Consultas, v.ComLembrete, v.Liberada));
        Assert.Contains("desligados", v.Aviso);
        Assert.Equal(["10:00", "11:00"], Assert.Single(v.Dias).Consultas.Select(c => c.Hora));

        var l = await Ler<LembretesLiberados>(await x.Dono.PostAsync($"{Rota}/importacoes/{g.ImportacaoId}/liberar", null));
        Assert.Equal((2, 4), (l.Consultas, l.Lembretes));
        Assert.All(await LembretesAsync(x.C.Id), x => Assert.Equal((EstadoLembrete.Pendente, null), (x.Estado, x.Motivo)));
        await RecusaAsync(await x.Dono.PostAsync($"{Rota}/importacoes/{g.ImportacaoId}/liberar", null), HttpStatusCode.Conflict, "já foram liberados");
        Assert.Equal("liberada", Assert.Single((await x.Dono.GetFromJsonAsync<TelaDeAgenda>(Rota))!.Importacoes).Situacao);
        Assert.True((await x.Dono.GetFromJsonAsync<GuiaDaImplantacao>("/api/implantacao/guia"))!.Passos.Single(p => p.Codigo == "agenda_marcada").Feito);
    }

    // ==================================================================== desfazer
    [Fact]
    public async Task DESFAZER_TIRA_SO_O_QUE_NINGUEM_MEXEU_E_A_PLANILHA_PODE_VOLTAR()
    {
        var x = await CenarioAsync();
        var antes = (await PacientesAsync(x.C.Id)).Count;
        LinhaAgenda[] linhas = [Linha("Ana Fica", "08:00", "84988880001"), Linha("Ana Fica", "09:00", "84988880001", 1), Linha("Beto Sai", "10:00", "84988880002")];
        var g = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, Pedido(linhas)));
        var consultas = await ConsultasAsync(x.C.Id);
        await Task.Delay(5);
        (await x.Dono.PostAsJsonAsync($"/api/consultas/{consultas[0].Id}/estado", new { estado = "confirmada" })).EnsureSuccessStatusCode();

        var rota = $"{Rota}/importacoes/{g.ImportacaoId}/desfazer";
        var efeito = (await x.Dono.GetFromJsonAsync<EfeitoNaAgenda>(rota))!;
        Assert.Equal((2, 1, 1), (efeito.Apagar, efeito.Manter, efeito.PacientesQueSaem));
        Assert.Equal(3, (await ConsultasAsync(x.C.Id)).Count);   // só leu
        var feito = await Ler<EfeitoNaAgenda>(await x.Dono.PostAsync(rota, null));
        Assert.Equal((2, 1), (feito.Apagar, feito.PacientesQueSaem));
        Assert.Equal(consultas[0].Id, Assert.Single(await ConsultasAsync(x.C.Id)).Id);
        Assert.Equal(antes + 1, (await PacientesAsync(x.C.Id)).Count);
        // A que ficou é consulta comum da clínica: o lembrete dela não pode ficar parado para sempre.
        Assert.All(await LembretesAsync(x.C.Id), l => Assert.Equal((consultas[0].Id, EstadoLembrete.Pendente), (l.ConsultaId, l.Estado)));
        await RecusaAsync(await x.Dono.PostAsync(rota, null), HttpStatusCode.Conflict, "já foi desfeita");
        await RecusaAsync(await x.Dono.PostAsync($"{Rota}/importacoes/{g.ImportacaoId}/liberar", null), HttpStatusCode.Conflict, "já foi desfeita");

        var outra = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, Pedido(linhas)));
        Assert.Equal((2, 1), (outra.Consultas, outra.JaNaAgenda));
    }

    [Fact]
    public async Task DOIS_ENVIOS_AO_MESMO_TEMPO_GRAVAM_UMA_VEZ()
    {
        var x = await CenarioAsync();
        var p = Pedido([Linha("Ana Nova", "08:00"), Linha("Beto Novo", "09:00", "84988880002")]);
        var r = await Task.WhenAll(ImportarAsync(x.Dono, p), ImportarAsync(x.Dono, p));
        Assert.All(r, y => Assert.Equal(HttpStatusCode.OK, y.StatusCode));
        Assert.Equal(2, (await ConsultasAsync(x.C.Id)).Count);
    }

    // ==================================================================== quem pode
    [Fact]
    public async Task E_SO_DO_DONO_E_UMA_CLINICA_NAO_VE_NEM_MEXE_NA_DA_OUTRA()
    {
        var x = await CenarioAsync();
        var y = await CenarioAsync();
        var g = await Ler<AgendaImportada>(await ImportarAsync(x.Dono, Pedido([Linha("Ana Nova", "08:00")])));
        foreach (var email in new[] { x.C.Recepcionista.Email, x.C.Medico.Email })
        {
            var q = await api.ComoAsync(email);
            Assert.Equal(HttpStatusCode.Forbidden, (await q.GetAsync(Rota)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ImportarAsync(q, Pedido([Linha("Beto", "09:00")]))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await q.PostAsync($"{Rota}/importacoes/{g.ImportacaoId}/liberar", null)).StatusCode);
        }
        Assert.Empty((await y.Dono.GetFromJsonAsync<TelaDeAgenda>(Rota))!.Importacoes);
        Assert.Equal(HttpStatusCode.NotFound, (await y.Dono.GetAsync($"{Rota}/importacoes/{g.ImportacaoId}")).StatusCode);
        foreach (var acao in new[] { "liberar", "desfazer" })
            Assert.Equal(HttpStatusCode.NotFound, (await y.Dono.PostAsync($"{Rota}/importacoes/{g.ImportacaoId}/{acao}", null)).StatusCode);
        // Id de paciente ou de profissional da outra clínica não entra.
        var alheia = (await ConsultasAsync(x.C.Id)).Single();
        var r = await ConferirAsync(y.Dono, Linha("Ana Nova", "08:00") with { PacienteId = alheia.PacienteId }, Linha("Ana Nova", "09:00") with { ProfissionalId = x.Marina });
        Assert.Equal(["paciente", "profissional"], r.Linhas.Select(l => Assert.Single(l.Erros).Key));
        Assert.True((await ConferirAsync(y.Dono, Linha("Ana Nova", "08:00"))).Linhas[0] is { Situacao: "nova", PacienteNovo: true, Parecido: null });
        // E o banco recusa consulta apontando para a importação de outra clínica.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = y.C.Id });
        db.Pacientes.Add(new Paciente { ClinicaId = y.C.Id, Nome = "Cruzado", ImportacaoAgendaId = g.ImportacaoId });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
