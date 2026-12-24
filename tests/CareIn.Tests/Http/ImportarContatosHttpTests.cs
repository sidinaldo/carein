using System.Net;
using System.Net.Http.Json;
using System.Text;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== IMPLANTAÇÃO, ETAPA 3: IMPORTAR CONTATOS =====================
/// Uma linha com erro e nada é gravado; repetir a lista não duplica; desfazer tira só o que ninguém usou;
/// importar não envia mensagem; e só recebe lembrete quem a regra declarada autoriza.
/// =====================================================================================</summary>
[Collection("banco")]
public sealed class ImportarContatosHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Id1(long Id);

    private async Task<(Semente.ClinicaSemeada C, HttpClient Dono)> ClinicaAsync()
    {
        var c = await Semente.ClinicaAsync("Contatos");
        return (c, await api.ComoAsync(c.Dono.Email));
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

    private static async Task<ConferenciaDeContatos> LerTextoAsync(HttpClient dono, string texto, string ddd = "84") =>
        await Ler<ConferenciaDeContatos>(await dono.PostAsync("/api/contatos/ler",
            new MultipartFormDataContent { { new StringContent(texto), "texto" }, { new StringContent(ddd), "dddPadrao" } }));

    private static PedidoDeContatos Pedido(IEnumerable<LinhaContato> linhas, string? regra = "todos", string? origem = "cadastro_da_clinica",
        string? detalhe = null, bool confirmo = true) => new([.. linhas], "84", origem, detalhe, regra, confirmo, "Lista colada");

    private static Task<HttpResponseMessage> ImportarAsync(HttpClient dono, PedidoDeContatos p) => dono.PostAsJsonAsync("/api/contatos/importar", p);
    private static async Task<ConferenciaDeContatos> ConferirAsync(HttpClient dono, PedidoDeContatos p) =>
        await Ler<ConferenciaDeContatos>(await dono.PostAsJsonAsync("/api/contatos/conferir", p));

    private static async Task<List<Paciente>> PacientesAsync(long clinica)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        return await db.Pacientes.IgnoreQueryFilters().AsNoTracking().Where(p => p.ClinicaId == clinica).OrderBy(p => p.Id).ToListAsync();
    }

    private static readonly LinhaContato Ana = new("Ana Importada", "98888-0001"), Beto = new("Beto Importado", "(84) 98888-0002");

    // ==================================================================== ler e gravar
    [Fact]
    public async Task LISTA_VIRA_PACIENTE_COM_DDD_E_ORIGEM_E_REPETIR_NAO_DUPLICA()
    {
        var (c, dono) = await ClinicaAsync();
        var antes = (await PacientesAsync(c.Id)).Count;
        var texto = "Nome;Celular;Nascimento;CPF;Lembrete;Convênio\nana  lima;98888-7777;31/12/80;;sim;Plano X\nBruno Reis;(84) 3222-1100;29221;;;\n" +
                    "Ana Lima;84 98888-7777;;;;\nCarla Sem Fone;;;;não;\n";
        var r = await LerTextoAsync(dono, texto);
        Assert.Equal((3, 0, 1, 0), (r.Novos, r.JaCadastrados, r.Repetidos, r.ComErro));
        Assert.Equal(["Convênio"], r.ColunasIgnoradas);
        Assert.Equal("(84) 98888-7777", r.Linhas[0].Telefone);
        Assert.Null(r.Linhas[0].RecebeLembrete);   // falta escolher a regra
        Assert.Equal(antes, (await PacientesAsync(c.Id)).Count);   // ler não grava

        var pedido = Pedido(r.Linhas.Select(l => l.Linha));
        var g = await Ler<ContatosImportados>(await ImportarAsync(dono, pedido));
        Assert.Equal((3, 1, 1), (g.Criados, g.Repetidos, g.Recebem));
        var novos = (await PacientesAsync(c.Id)).Where(p => p.ImportacaoId == g.ImportacaoId).ToList();
        Assert.Equal(["5584988887777", null, null], novos.Select(p => p.Telefone));
        Assert.Equal(new DateOnly(1980, 12, 31), novos[0].DataNascimento);
        Assert.Equal(new DateOnly(1980, 1, 1), novos[1].DataNascimento);   // o número que o Excel usa para data
        Assert.Equal("Telefone fixo: (84) 3222-1100", novos[1].Observacao);
        Assert.Equal(AutorizacaoLembrete.Recusado, novos[2].AutorizacaoLembrete);

        var de_novo = await LerTextoAsync(dono, texto);
        Assert.Equal((0, 4, 0), (de_novo.Novos, de_novo.JaCadastrados, de_novo.ComErro));
        var outra = await Ler<ContatosImportados>(await ImportarAsync(dono, pedido));
        Assert.Equal((null, 0, 4), (outra.ImportacaoId, outra.Criados, outra.JaCadastrados));
        Assert.Equal(antes + 3, (await PacientesAsync(c.Id)).Count);

        var tela = (await dono.GetFromJsonAsync<TelaDeContatos>("/api/contatos"))!;
        Assert.Equal("84", tela.DddSugerido);   // a clínica não tem telefone: vem dos pacientes
        var feita = Assert.Single(tela.Importacoes);
        Assert.Equal((3, "Lista colada", "Cadastro da própria clínica"), (feita.Criados, feita.Fonte, feita.Origem));
        Assert.True((await dono.GetFromJsonAsync<GuiaDaImplantacao>("/api/implantacao/guia"))!.Passos.Single(p => p.Codigo == "contatos").Feito);
    }

    [Fact]
    public async Task UMA_LINHA_COM_ERRO_E_NADA_E_GRAVADO_E_TIRAR_A_LINHA_RESOLVE()
    {
        var (c, dono) = await ClinicaAsync();
        var antes = (await PacientesAsync(c.Id)).Count;
        LinhaContato[] linhas =
        [
            Ana, new(""), new("Sem DDD Certo", "(20) 98888-7777"), new("Data Ruim", "84977770001", "31/02/1980"), new("Cpf Ruim", "84977770002", Cpf: "11111111111"),
            new("Email Ruim", "84977770003", Email: "ana@"), new("Talvez", "84977770004", Lembrete: "talvez")
        ];
        var r = await ConferirAsync(dono, Pedido(linhas));
        Assert.Equal((1, 6), (r.Novos, r.ComErro));
        Assert.Equal(["nome", "telefone", "dataNascimento", "cpf", "email", "lembrete"], r.Linhas.Skip(1).Select(l => Assert.Single(l.Erros).Key));
        await RecusaAsync(await ImportarAsync(dono, Pedido(linhas)), HttpStatusCode.BadRequest, "Nada foi gravado");
        Assert.Equal(antes, (await PacientesAsync(c.Id)).Count);
        Assert.Empty((await dono.GetFromJsonAsync<TelaDeContatos>("/api/contatos"))!.Importacoes);

        // Desmarcadas, as linhas com erro não seguram o resto nem entram.
        var g = await Ler<ContatosImportados>(await ImportarAsync(dono, Pedido(linhas.Select((l, i) => l with { Incluir = i == 0 }))));
        Assert.Equal(1, g.Criados);
    }

    [Fact]
    public async Task SEM_ORIGEM_REGRA_OU_CONFIRMACAO_NAO_IMPORTA()
    {
        var (_, dono) = await ClinicaAsync();
        await RecusaAsync(await ImportarAsync(dono, Pedido([Ana], origem: null)), HttpStatusCode.BadRequest, "de onde vêm");
        await RecusaAsync(await ImportarAsync(dono, Pedido([Ana], regra: null)), HttpStatusCode.BadRequest, "quem pode receber");
        await RecusaAsync(await ImportarAsync(dono, Pedido([Ana], confirmo: false)), HttpStatusCode.BadRequest, "Confirme");
        await RecusaAsync(await ImportarAsync(dono, Pedido([Ana], origem: "outra", regra: "marcados")), HttpStatusCode.BadRequest, "Escreva de onde");
        await RecusaAsync(await ImportarAsync(dono, Pedido([Ana], origem: "outra", detalhe: "Feira de saúde")), HttpStatusCode.BadRequest, "Sim de cada pessoa");
        Assert.Equal(1, (await Ler<ContatosImportados>(await ImportarAsync(dono, Pedido([Ana], "marcados", "outra", "Feira de saúde")))).Criados);
    }

    [Fact]
    public async Task AGENDA_DO_CELULAR_VEM_DESMARCADA_E_SO_ENTRA_QUEM_FOI_ESCOLHIDO()
    {
        var (c, dono) = await ClinicaAsync();
        var vcf = "BEGIN:VCARD\nFN:Paciente Um\nTEL:98888-0101\nEND:VCARD\nBEGIN:VCARD\nFN:Pizzaria\nTEL:3222-1100\nEND:VCARD\n";
        var r = await Ler<ConferenciaDeContatos>(await dono.PostAsync("/api/contatos/ler",
            new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(vcf)), "arquivo", "contatos.vcf" }, { new StringContent("84"), "dddPadrao" } }));
        Assert.Equal(2, r.Linhas.Count);
        Assert.All(r.Linhas, l => Assert.False(l.Linha.Incluir));
        Assert.Equal(0, r.Novos);
        await Ler<ContatosImportados>(await ImportarAsync(dono, Pedido(r.Linhas.Select((l, i) => l.Linha with { Incluir = i == 0 }), origem: "agenda_do_celular")));
        var nomes = (await PacientesAsync(c.Id)).Select(p => p.Nome).ToList();
        Assert.Contains("Paciente Um", nomes);
        Assert.DoesNotContain("Pizzaria", nomes);
    }

    // ==================================================================== quem recebe
    [Fact]
    public async Task IMPORTAR_NAO_ENVIA_NADA_E_O_LEMBRETE_SO_SAI_PARA_QUEM_AUTORIZOU()
    {
        var (c, dono) = await ClinicaAsync();
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.NumerosListaNegra.Add(new NumeroListaNegra { ClinicaId = c.Id, Telefone = "5584988880009", TelefoneChave = "5584988880009", CriadoEm = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        LinhaContato[] linhas = [Ana with { Lembrete = "sim" }, Beto, new("Caio Importado", "84988880009", Lembrete: "sim")];
        var pedido = Pedido(linhas, "marcados");
        var conferida = await ConferirAsync(dono, pedido);
        Assert.Equal([true, false, false], conferida.Linhas.Select(l => l.RecebeLembrete));
        Assert.Contains("pediu para não receber", conferida.Linhas[2].SemLembretePorque);
        await Ler<ContatosImportados>(await ImportarAsync(dono, pedido));
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            Assert.False(await db.Mensagens.IgnoreQueryFilters().AnyAsync(m => m.ClinicaId == c.Id));
            Assert.False(await db.Conversas.IgnoreQueryFilters().AnyAsync(m => m.ClinicaId == c.Id));
            Assert.False(await db.Lembretes.IgnoreQueryFilters().AnyAsync(m => m.ClinicaId == c.Id));
            Assert.True(await db.NumerosListaNegra.IgnoreQueryFilters().AnyAsync(n => n.ClinicaId == c.Id));
        }

        var pacientes = await PacientesAsync(c.Id);
        long De(LinhaContato l) => pacientes.Single(p => p.Nome == l.Nome).Id;
        Assert.All(await LembretesDeAsync(await MarcarAsync(dono, De(Ana))), l => Assert.Equal(EstadoLembrete.Pendente, l.Estado));
        var doBeto = await MarcarAsync(dono, De(Beto));
        Assert.All(await LembretesDeAsync(doBeto), l => Assert.Equal((EstadoLembrete.Descartado, "O paciente ainda não autorizou receber lembretes."), (l.Estado, l.Motivo)));

        // A recepção registra a autorização: o lembrete da consulta já marcada volta para a fila.
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        await RecusaAsync(await recepcao.PostAsJsonAsync($"/api/pacientes/{De(Beto)}/autorizacao-lembrete", new { como = "" }), HttpStatusCode.BadRequest, "como a pessoa autorizou");
        (await recepcao.PostAsJsonAsync($"/api/pacientes/{De(Beto)}/autorizacao-lembrete", new { como = "No balcão" })).EnsureSuccessStatusCode();
        Assert.All(await LembretesDeAsync(doBeto), l => Assert.Equal((EstadoLembrete.Pendente, null), (l.Estado, l.Motivo)));
        var ficha = (await dono.GetFromJsonAsync<PrivacidadePaciente>($"/api/pacientes/{De(Beto)}/privacidade"))!;
        Assert.Equal("autorizado", ficha.AutorizacaoLembrete);
        Assert.Contains("Cadastro da própria clínica", ficha.Origem);
        Assert.Contains(ficha.Historico, h => h.Acao == "autorizou" && h.Motivo == "No balcão");
    }

    [Fact]
    public async Task MARCAR_PELA_AGENDA_ONLINE_AUTORIZA_O_LEMBRETE()
    {
        var (c, dono) = await ClinicaAsync();
        await Ler<ContatosImportados>(await ImportarAsync(dono, Pedido([Ana], "ninguem")));
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = "Clínica Contatos", fusoHorario = "America/Fortaleza", portalAtivo = true, portalExigeAprovacao = false })).EnsureSuccessStatusCode();
        await MarcarAsync(dono, (await PacientesAsync(c.Id))[0].Id);
        var prof = (await dono.GetFromJsonAsync<List<Id1>>("/api/profissionais"))!.Single().Id;
        var dia = DateTime.UtcNow.AddDays(6).ToString("yyyy-MM-dd");
        (await api.CreateClient().PostAsJsonAsync($"/api/portal/{c.Slug}/marcar",
            new { profissionalId = prof, inicio = $"{dia}T10:00", nome = Ana.Nome, whatsapp = Ana.Telefone!.Insert(0, "84 ") })).EnsureSuccessStatusCode();
        Assert.Equal(AutorizacaoLembrete.Autorizado, Assert.Single(await PacientesAsync(c.Id), p => p.Nome == Ana.Nome).AutorizacaoLembrete);
    }

    private static async Task<long> MarcarAsync(HttpClient dono, long paciente)
    {
        var prof = (await Ler<Id1>(await dono.PostAsJsonAsync("/api/profissionais", new { nome = $"Dra. {Guid.NewGuid():N}"[..20], duracaoPadraoMinutos = 30 }))).Id;
        (await dono.PutAsJsonAsync($"/api/profissionais/{prof}/grade", new { turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "12:00" }) })).EnsureSuccessStatusCode();
        var dia = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd");
        return (await Ler<Id1>(await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof, pacienteId = paciente, inicio = $"{dia}T09:00", forcarEncaixe = false }))).Id;
    }

    private static async Task<List<Lembrete>> LembretesDeAsync(long consulta)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var l = await db.Lembretes.IgnoreQueryFilters().AsNoTracking().Where(x => x.ConsultaId == consulta).ToListAsync();
        Assert.NotEmpty(l);
        return l;
    }

    // ==================================================================== desfazer
    [Fact]
    public async Task DESFAZER_TIRA_SO_QUEM_NINGUEM_USOU_E_A_LISTA_PODE_VOLTAR()
    {
        var (c, dono) = await ClinicaAsync();
        var antes = (await PacientesAsync(c.Id)).Select(p => p.Id).ToList();
        LinhaContato[] linhas = [Ana, Beto, new("Caio Importado", "84988880003")];
        var g = await Ler<ContatosImportados>(await ImportarAsync(dono, Pedido(linhas)));
        var pacientes = await PacientesAsync(c.Id);
        await MarcarAsync(dono, pacientes.Single(p => p.Nome == Ana.Nome).Id);
        var beto = pacientes.Single(p => p.Nome == Beto.Nome).Id;
        await Task.Delay(5);
        (await dono.PutAsJsonAsync($"/api/pacientes/{beto}", new { nome = Beto.Nome, telefone = Beto.Telefone, observacao = "Alterado" })).EnsureSuccessStatusCode();

        var rota = $"/api/contatos/importacoes/{g.ImportacaoId}/desfazer";
        var efeito = (await dono.GetFromJsonAsync<EfeitoDeDesfazer>(rota))!;
        Assert.Equal((1, 2, 2), (efeito.Apagar, efeito.Manter, efeito.Motivos.Count));
        Assert.Equal(antes.Count + 3, (await PacientesAsync(c.Id)).Count);   // só leu
        Assert.Equal(1, (await Ler<EfeitoDeDesfazer>(await dono.PostAsync(rota, null))).Apagar);
        var depois = await PacientesAsync(c.Id);
        Assert.Equal([.. antes, .. pacientes.Where(p => p.Nome == Ana.Nome || p.Nome == Beto.Nome).Select(p => p.Id)], depois.Select(p => p.Id));
        await RecusaAsync(await dono.PostAsync(rota, null), HttpStatusCode.Conflict, "já foi desfeita");
        var feita = Assert.Single((await dono.GetFromJsonAsync<TelaDeContatos>("/api/contatos"))!.Importacoes);
        Assert.Equal(1, feita.Apagados);
        Assert.NotNull(feita.DesfeitaEm);

        var outra = await Ler<ContatosImportados>(await ImportarAsync(dono, Pedido(linhas)));
        Assert.Equal((1, 2), (outra.Criados, outra.JaCadastrados));
    }

    [Fact]
    public async Task DOIS_ENVIOS_AO_MESMO_TEMPO_GRAVAM_UMA_VEZ()
    {
        var (c, dono) = await ClinicaAsync();
        var antes = (await PacientesAsync(c.Id)).Count;
        var r = await Task.WhenAll(ImportarAsync(dono, Pedido([Ana, Beto])), ImportarAsync(dono, Pedido([Ana, Beto])));
        Assert.All(r, x => Assert.Equal(HttpStatusCode.OK, x.StatusCode));
        Assert.Equal(antes + 2, (await PacientesAsync(c.Id)).Count);
    }

    // ==================================================================== quem pode
    [Fact]
    public async Task E_SO_DO_DONO_E_UMA_CLINICA_NAO_VE_NEM_DESFAZ_A_DA_OUTRA()
    {
        var (c, dono) = await ClinicaAsync();
        var (d, vizinho) = await ClinicaAsync();
        var g = await Ler<ContatosImportados>(await ImportarAsync(dono, Pedido([Ana])));
        foreach (var email in new[] { c.Recepcionista.Email, c.Medico.Email })
        {
            var x = await api.ComoAsync(email);
            Assert.Equal(HttpStatusCode.Forbidden, (await x.GetAsync("/api/contatos")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ImportarAsync(x, Pedido([Beto]))).StatusCode);
        }
        Assert.Empty((await vizinho.GetFromJsonAsync<TelaDeContatos>("/api/contatos"))!.Importacoes);
        Assert.Equal(HttpStatusCode.NotFound, (await vizinho.PostAsync($"/api/contatos/importacoes/{g.ImportacaoId}/desfazer", null)).StatusCode);
        // O mesmo contato é novo na outra clínica: a conferência não conta que ele existe aqui.
        Assert.Equal("novo", Assert.Single((await ConferirAsync(vizinho, Pedido([Ana]))).Linhas).Situacao);
        Assert.Single(await PacientesAsync(c.Id), p => p.ImportacaoId == g.ImportacaoId);
        // E o banco recusa paciente apontando para a importação de outra clínica.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = d.Id });
        db.Pacientes.Add(new Paciente { ClinicaId = d.Id, Nome = "Cruzado", ImportacaoId = g.ImportacaoId });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
