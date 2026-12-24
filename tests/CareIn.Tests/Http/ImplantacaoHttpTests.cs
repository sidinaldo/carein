using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Servicos;
using CareIn.Infra.Servicos;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== IMPLANTAÇÃO, ETAPA 1: TIPO DE CLÍNICA =====================
/// O operador cria a clínica já com o modelo; o dono confere, desmarca e ajusta. Aplicar nunca apaga nem
/// renomeia, reaplicar não duplica, e nada atravessa de uma clínica para outra.
/// =======================================================================================</summary>
[Collection("banco")]
public sealed class ImplantacaoHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Criada(long ClinicaId, string Slug, long DonoId);
    private sealed record Tc(string Nome, int DuracaoMinutos);
    private sealed record Previa(List<string> Especialidades, List<Tc> TiposConsulta);
    private sealed record Opcao(string Tipo, string Nome, bool PedeAreas, bool EhArea);
    private sealed record LinhaEsp(string Nome, string Situacao, bool Marcada);
    private sealed record LinhaTc(string Nome, string Situacao, bool Marcada, int DuracaoMinutos, int DuracaoSugerida);
    private sealed record Conferencia(string? TipoSalvo, List<string> AreasSalvas, string? Tipo, List<string> Areas,
        List<LinhaEsp> Especialidades, List<LinhaTc> TiposConsulta, List<string> ForaDoModelo);
    private sealed record Aplicado(int Criados, int Reativados, int Desativados, int DuracoesAlteradas, Conferencia Conferencia);
    private sealed record LinhaOperador(long Id, string? TipoNome);

    private async Task<HttpResponseMessage> OperadorAsync(HttpMethod metodo, string rota, object? corpo = null, string? chave = ApiDeTeste.ChaveAdmin)
    {
        var p = new HttpRequestMessage(metodo, rota);
        if (corpo is not null) p.Content = JsonContent.Create(corpo);
        if (chave is not null) p.Headers.Add("X-Chave-Admin", chave);
        return await api.CreateClient().SendAsync(p);
    }

    private async Task<(Criada Clinica, HttpClient Dono)> CriarAsync(string? tipo, string[]? areas = null)
    {
        var s = Guid.NewGuid().ToString("N")[..8];
        var email = $"dono.{s}@teste.local";
        // Pelo serviço, não pela rota: a rota tem o teto de criações por hora.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var criada = await new ServicoCadastro(db, TimeProvider.System).CriarClinicaAsync(
            new NovaClinica("Clínica Modelo", $"modelo-{s}", null, "Dona Modelo", email, Semente.SenhaPadrao, tipo, areas), null, default);
        return (new Criada(criada.ClinicaId, criada.Slug, criada.DonoId), await api.ComoAsync(email));
    }

    private static async Task<T> Ler<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static object Pedido(Conferencia c, string? desmarcar = null, (string Nome, int Minutos)? duracao = null, string? marcar = null) => new
    {
        tipo = c.Tipo, areas = c.Areas,
        especialidades = c.Especialidades.Select(e => new { nome = e.Nome, marcada = e.Nome == marcar || e.Marcada && e.Nome != desmarcar }),
        tiposConsulta = c.TiposConsulta.Select(t => new
        {
            nome = t.Nome, marcada = t.Nome == marcar || t.Marcada && t.Nome != desmarcar,
            duracaoMinutos = duracao?.Nome == t.Nome ? duracao.Value.Minutos : t.DuracaoMinutos
        })
    };

    public static TheoryData<string> TiposSimples => new("consultorio_medico", "odontologia", "psicologia", "fisioterapia", "nutricao", "estetica", "outro");

    [Theory, MemberData(nameof(TiposSimples))]
    public async Task CADA_TIPO_NASCE_COM_O_QUE_A_PREVIA_MOSTROU(string tipo)
    {
        var previa = await Ler<Previa>(await OperadorAsync(HttpMethod.Get, $"/api/admin/operador/modelos/previa?tipo={tipo}"));
        var (_, dono) = await CriarAsync(tipo);
        var especialidades = await dono.GetFromJsonAsync<List<LinhaNome>>("/api/especialidades");
        var tipos = await dono.GetFromJsonAsync<List<LinhaTipo>>("/api/tipos-consulta");
        Assert.Equal(previa.Especialidades.Order(), especialidades!.Select(e => e.Nome).Order());
        Assert.Equal(previa.TiposConsulta.OrderBy(t => t.Nome), tipos!.Select(t => new Tc(t.Nome, t.DuracaoMinutos)).OrderBy(t => t.Nome));
        Assert.All(tipos!, t => Assert.Null(t.PrecoReferencia));

        // Acabou de nascer: a conferência abre com tudo marcado e nada a criar.
        var c = (await dono.GetFromJsonAsync<Conferencia>("/api/implantacao/modelo"))!;
        Assert.Equal(tipo, c.TipoSalvo);
        Assert.All(c.Especialidades, e => Assert.True(e is { Situacao: "ativa", Marcada: true }));
        Assert.All(c.TiposConsulta, t => Assert.True(t is { Situacao: "ativa", Marcada: true }));
        Assert.Empty(c.ForaDoModelo);
    }
    private sealed record LinhaNome(string Nome, bool Ativa);
    private sealed record LinhaTipo(long Id, string Nome, int DuracaoMinutos, decimal? PrecoReferencia, bool Ativo);

    [Fact]
    public async Task MULTIPROFISSIONAL_SOMA_AS_AREAS_E_SEPARA_NOME_COM_DURACAO_DIFERENTE()
    {
        var previa = await Ler<Previa>(await OperadorAsync(HttpMethod.Get,
            "/api/admin/operador/modelos/previa?tipo=multiprofissional&areas=fisioterapia&areas=odontologia&areas=psicologia"));
        Assert.Contains(new Tc("Avaliação (Odontologia)", 30), previa.TiposConsulta);
        Assert.Contains(new Tc("Avaliação (Fisioterapia)", 60), previa.TiposConsulta);
        Assert.DoesNotContain(previa.TiposConsulta, t => t.Nome == "Avaliação");
        // Psicologia e fisioterapia têm "Sessão" de 50 min: é uma só.
        Assert.Single(previa.TiposConsulta, t => t.Nome == "Sessão");

        var (criada, dono) = await CriarAsync("multiprofissional", ["fisioterapia", "odontologia"]);
        var c = (await dono.GetFromJsonAsync<Conferencia>("/api/implantacao/modelo"))!;
        Assert.Equal(["odontologia", "fisioterapia"], c.AreasSalvas);

        // Somar uma área depois: só o que é dela é novo.
        var mais = (await dono.GetFromJsonAsync<Conferencia>(
            "/api/implantacao/modelo?tipo=multiprofissional&areas=odontologia&areas=fisioterapia&areas=nutricao"))!;
        Assert.Equal(["Nutrição clínica", "Nutrição esportiva"], mais.Especialidades.Where(e => e.Situacao == "nova").Select(e => e.Nome));

        var lista = await Ler<List<LinhaOperador>>(await OperadorAsync(HttpMethod.Get, "/api/admin/operador/clinicas"));
        Assert.Equal("Multiprofissional", lista.Single(l => l.Id == criada.ClinicaId).TipoNome);
    }

    [Fact]
    public async Task O_CATALOGO_CABE_NAS_REGRAS_DOS_CADASTROS()
    {
        var tudo = ModelosDeClinica.Montar(TipoClinica.Multiprofissional, ModelosDeClinica.Areas.ToArray());
        Assert.Equal(tudo.Especialidades.Count, tudo.Especialidades.Select(e => e.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(tudo.TiposConsulta.Count, tudo.TiposConsulta.Select(t => t.Nome.ToLowerInvariant()).Distinct().Count());
        Assert.All(tudo.TiposConsulta, t => Assert.True(t.Nome.Length <= 80 && t.DuracaoMinutos is >= 5 and <= 480 && t.DuracaoMinutos % 5 == 0));
        var opcoes = await Ler<List<Opcao>>(await OperadorAsync(HttpMethod.Get, "/api/admin/operador/modelos"));
        Assert.Equal(8, opcoes.Count);
        Assert.Equal("multiprofissional", Assert.Single(opcoes, o => o.PedeAreas).Tipo);
        Assert.Equal(6, opcoes.Count(o => o.EhArea));
    }

    [Fact]
    public async Task DONO_DESMARCA_E_AJUSTA_SEM_APAGAR_E_REAPLICAR_NAO_DUPLICA()
    {
        var (criada, dono) = await CriarAsync("odontologia");
        // Preço posto pelo dono e cadastro próprio: aplicar o modelo não mexe neles.
        var limpeza = (await dono.GetFromJsonAsync<List<LinhaTipo>>("/api/tipos-consulta"))!.Single(t => t.Nome == "Limpeza");
        (await dono.PutAsJsonAsync($"/api/tipos-consulta/{limpeza.Id}", new { nome = "Limpeza", duracaoMinutos = 40, precoReferencia = 180m, ativo = true })).EnsureSuccessStatusCode();
        (await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Periodontia" })).EnsureSuccessStatusCode();

        var c = (await dono.GetFromJsonAsync<Conferencia>("/api/implantacao/modelo"))!;
        Assert.Equal(["Periodontia"], c.ForaDoModelo);
        var r = await Ler<Aplicado>(await dono.PutAsJsonAsync("/api/implantacao/modelo", Pedido(c, "Ortodontia", ("Limpeza", 45))));
        Assert.Equal((0, 0, 1, 1), (r.Criados, r.Reativados, r.Desativados, r.DuracoesAlteradas));
        Assert.Equal(("desativada", false), r.Conferencia.Especialidades.Where(e => e.Nome == "Ortodontia").Select(e => (e.Situacao, e.Marcada)).Single());

        // De novo, igual: nada muda e nada se repete.
        r = await Ler<Aplicado>(await dono.PutAsJsonAsync("/api/implantacao/modelo", Pedido(r.Conferencia)));
        Assert.Equal((0, 0, 0, 0), (r.Criados, r.Reativados, r.Desativados, r.DuracoesAlteradas));

        // Marcar de volta reativa a mesma linha.
        r = await Ler<Aplicado>(await dono.PutAsJsonAsync("/api/implantacao/modelo", Pedido(r.Conferencia, marcar: "Ortodontia")));
        Assert.Equal((0, 1, 0, 0), (r.Criados, r.Reativados, r.Desativados, r.DuracoesAlteradas));

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var especialidades = await db.Especialidades.IgnoreQueryFilters().Where(e => e.ClinicaId == criada.ClinicaId).ToListAsync();
        Assert.Equal(6, especialidades.Count);
        Assert.Contains(especialidades, e => e.Nome == "Periodontia" && e.Ativa);
        var tc = await db.TiposConsulta.IgnoreQueryFilters().SingleAsync(t => t.ClinicaId == criada.ClinicaId && t.Nome == "Limpeza");
        Assert.Equal((45, 180m), (tc.DuracaoMinutos, tc.PrecoReferencia));
        Assert.Equal(3, await db.EventosAcesso.IgnoreQueryFilters().CountAsync(e => e.ClinicaId == criada.ClinicaId && e.Acao == AcoesTrilha.ModeloDeClinicaAplicado));
    }

    [Fact]
    public async Task CLINICA_ANTIGA_ESCOLHE_O_TIPO_DEPOIS_E_APROVEITA_O_QUE_JA_TEM()
    {
        var (criada, dono) = await CriarAsync(null);
        var c = (await dono.GetFromJsonAsync<Conferencia>("/api/implantacao/modelo"))!;
        Assert.Null(c.Tipo);
        Assert.Empty(c.Especialidades);

        (await dono.PostAsJsonAsync("/api/especialidades", new { nome = "CARDIOLOGIA" })).EnsureSuccessStatusCode();
        c = (await dono.GetFromJsonAsync<Conferencia>("/api/implantacao/modelo?tipo=consultorio_medico"))!;
        Assert.Equal("ativa", c.Especialidades.Single(e => e.Nome == "CARDIOLOGIA").Situacao);

        // Conferir não grava; aplicar sem Pediatria não a cria, e ela não volta marcada.
        var r = await Ler<Aplicado>(await dono.PutAsJsonAsync("/api/implantacao/modelo", Pedido(c, "Pediatria")));
        Assert.Equal(6, r.Criados); // 4 especialidades e 2 tipos
        Assert.Equal(("nova", false), r.Conferencia.Especialidades.Where(e => e.Nome == "Pediatria").Select(e => (e.Situacao, e.Marcada)).Single());
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.Equal(5, await db.Especialidades.IgnoreQueryFilters().CountAsync(e => e.ClinicaId == criada.ClinicaId));
    }

    [Fact]
    public async Task RECUSAS_NAO_GRAVAM_NADA_E_CADA_CLINICA_SO_MEXE_NA_SUA()
    {
        var (a, donoA) = await CriarAsync("nutricao");
        var (b, _) = await CriarAsync("nutricao");
        async Task Recusa(object corpo)
        {
            var r = await donoA.PutAsJsonAsync("/api/implantacao/modelo", corpo);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("\"erro\"", await r.Content.ReadAsStringAsync());
        }
        await Recusa(new { tipo = "veterinaria" });
        await Recusa(new { tipo = (string?)null });
        await Recusa(new { tipo = "multiprofissional", areas = Array.Empty<string>() });
        await Recusa(new { tipo = "multiprofissional", areas = new[] { "outro" } });
        // A primeira linha é boa e a segunda não: nem a boa entra.
        await Recusa(new { tipo = "nutricao", especialidades = new[] { new { nome = "Nutrição clínica", marcada = false }, new { nome = "Cadastro qualquer", marcada = true } } });
        await Recusa(new { tipo = "nutricao", tiposConsulta = new[] { new { nome = "Retorno", marcada = true, duracaoMinutos = 7 } } });

        var c = (await donoA.GetFromJsonAsync<Conferencia>("/api/implantacao/modelo"))!;
        Assert.All(c.Especialidades, e => Assert.Equal("ativa", e.Situacao));
        await Ler<Aplicado>(await donoA.PutAsJsonAsync("/api/implantacao/modelo", Pedido(c, "Retorno")));
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.False((await db.TiposConsulta.IgnoreQueryFilters().SingleAsync(t => t.ClinicaId == a.ClinicaId && t.Nome == "Retorno")).Ativo);
        Assert.True((await db.TiposConsulta.IgnoreQueryFilters().SingleAsync(t => t.ClinicaId == b.ClinicaId && t.Nome == "Retorno")).Ativo);
    }

    [Fact]
    public async Task SO_O_DONO_CONFERE_E_O_CATALOGO_DO_OPERADOR_PEDE_A_CHAVE()
    {
        var c = await Semente.ClinicaAsync("ModeloAcesso");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/implantacao/modelo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PutAsJsonAsync("/api/implantacao/modelo", new { tipo = "outro" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/implantacao/modelo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await OperadorAsync(HttpMethod.Get, "/api/admin/operador/modelos", chave: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await OperadorAsync(HttpMethod.Get, "/api/admin/operador/modelos/previa?tipo=outro", chave: "errada")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OperadorAsync(HttpMethod.Get, "/api/admin/operador/modelos/previa?tipo=pet")).StatusCode);
    }

    [Fact]
    public async Task PELA_ROTA_TIPO_ERRADO_NAO_CRIA_CLINICA()
    {
        var s = Guid.NewGuid().ToString("N")[..8];
        var corpo = new { nome = "Clínica Rota", slug = $"rota-{s}", nomeDono = "Dona Rota", emailDono = $"rota.{s}@teste.local", tipo = "multiprofissional" };
        Assert.Equal(HttpStatusCode.BadRequest, (await OperadorAsync(HttpMethod.Post, "/api/admin/clinicas", corpo)).StatusCode);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.False(await db.Clinicas.IgnoreQueryFilters().AnyAsync(x => x.Slug == $"rota-{s}"));
    }
}
