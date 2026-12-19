using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Tests.Http;

/// <summary>Fase 2, bloco 2: profissionais (N:N especialidades, com ou sem login), especialidades e
/// tipos de consulta — pela API de verdade, com o banco segurando o isolamento.</summary>
[Collection("banco")]
public sealed class CadastrosClinicosHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Esp(long Id, string Nome, bool Ativa);
    private sealed record EspDoProf(long Id, string Nome);
    private sealed record Prof(long Id, string Nome, string? Registro, int DuracaoPadraoMinutos, string Cor, bool Ativo,
        long? UsuarioId, string? UsuarioNome, List<EspDoProf> Especialidades);
    private sealed record Tipo(long Id, string Nome, int DuracaoMinutos, decimal? PrecoReferencia, bool Ativo);
    private sealed record Passo(string Codigo, bool Feito);
    private sealed record Onboarding(List<Passo> Passos);

    private static async Task<T> Ler<T>(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<T>())!;

    private sealed record Opcoes(List<string> Cores, List<int> Duracoes, List<string> Salas);
    private sealed record Desativado(Prof Profissional, int ConsultasMarcadas);

    [Fact]
    public async Task OPCOES_DO_FORMULARIO_TRAZEM_PALETA_DURACOES_E_SALAS_SEM_REPETIR_GRAFIA()
    {
        var c = await Semente.ClinicaAsync("ProfOpc");
        var dono = await api.ComoAsync(c.Dono.Email);
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Bia", sala = "Sala 2" })).EnsureSuccessStatusCode();
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Caio", sala = "sala 2" })).EnsureSuccessStatusCode();
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Davi", sala = "Consultório 1" })).EnsureSuccessStatusCode();

        var o = (await dono.GetFromJsonAsync<Opcoes>("/api/profissionais/opcoes"))!;
        Assert.Equal(8, o.Cores.Count);
        Assert.Equal([15, 20, 30, 40, 60], o.Duracoes);
        Assert.Equal(["Consultório 1", "Sala 2"], o.Salas);

        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/profissionais/opcoes")).StatusCode);
    }

    [Fact]
    public async Task DESATIVAR_PELA_LINHA_EXIGE_MOTIVO_E_OUTRA_CLINICA_E_404()
    {
        var c = await Semente.ClinicaAsync("ProfDes");
        var outra = await Semente.ClinicaAsync("ProfDesB");
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = await Ler<Prof>(await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Saindo" }));

        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync($"/api/profissionais/{p.Id}/desativar", new { motivo = "" })).StatusCode);
        var r = await Ler<Desativado>(await dono.PostAsJsonAsync($"/api/profissionais/{p.Id}/desativar", new { motivo = "afastado" }));
        Assert.False(r.Profissional.Ativo);
        Assert.Equal(0, r.ConsultasMarcadas);

        var donoB = await api.ComoAsync(outra.Dono.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PostAsJsonAsync($"/api/profissionais/{p.Id}/desativar", new { motivo = "saiu" })).StatusCode);
    }

    [Fact]
    public async Task PROFISSIONAL_COM_ESPECIALIDADES_SEM_LOGIN_E_COR_DA_PALETA()
    {
        var c = await Semente.ClinicaAsync("Prof");
        var dono = await api.ComoAsync(c.Dono.Email);

        var cardio = await Ler<Esp>(await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Cardiologia" }));
        var clinica = await Ler<Esp>(await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Clínica geral" }));

        var resp = await dono.PostAsJsonAsync("/api/profissionais", new
        {
            nome = "Dra. Ana Souza", registro = "CRM-CE 12345", duracaoPadraoMinutos = 40,
            especialidadeIds = new[] { cardio.Id, clinica.Id }
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var ana = await Ler<Prof>(resp);
        Assert.Null(ana.UsuarioId);
        Assert.Equal(40, ana.DuracaoPadraoMinutos);
        Assert.Matches("^#[0-9a-f]{6}$", ana.Cor);
        Assert.Equal(["Cardiologia", "Clínica geral"], ana.Especialidades.Select(e => e.Nome));

        // Trocar as especialidades: tira uma, mantém a outra.
        var alterado = await dono.PutAsJsonAsync($"/api/profissionais/{ana.Id}", new
        {
            nome = "Dra. Ana Souza", registro = "CRM-CE 12345", duracaoPadraoMinutos = 30, cor = "#AABBCC",
            especialidadeIds = new[] { cardio.Id }, usuarioId = (long?)null, ativo = true
        });
        Assert.Equal(HttpStatusCode.OK, alterado.StatusCode);
        var depois = await Ler<Prof>(alterado);
        Assert.Equal("#aabbcc", depois.Cor);
        Assert.Equal([cardio.Id], depois.Especialidades.Select(e => e.Id));

        // Toda a equipe lê (a agenda precisa); o médico vê a lista.
        var medico = await api.ComoAsync(c.Medico.Email);
        var lista = await medico.GetFromJsonAsync<List<Prof>>("/api/profissionais");
        Assert.Single(lista!);

        var trilha = await dono.GetStringAsync("/api/trilha");
        Assert.Contains("profissional_criado", trilha);
        Assert.Contains("profissional_alterado", trilha);
    }

    [Fact]
    public async Task PROFISSIONAL_LIGADO_A_UM_LOGIN_SO_UMA_VEZ_E_DA_MESMA_CLINICA()
    {
        var c = await Semente.ClinicaAsync("ProfLogin");
        var outra = await Semente.ClinicaAsync("ProfLoginB");
        var dono = await api.ComoAsync(c.Dono.Email);

        var p = await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Médico", usuarioId = c.Medico.Id });
        Assert.Equal(HttpStatusCode.Created, p.StatusCode);
        Assert.Equal(c.Medico.Nome, (await Ler<Prof>(p)).UsuarioNome);

        var repetido = await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Outro nome", usuarioId = c.Medico.Id });
        Assert.Equal(HttpStatusCode.Conflict, repetido.StatusCode);

        // Login de outra clínica: 404, igual a inexistente.
        var cruzado = await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Intruso", usuarioId = outra.Medico.Id });
        Assert.Equal(HttpStatusCode.NotFound, cruzado.StatusCode);
    }

    [Fact]
    public async Task SO_QUEM_GERENCIA_CADASTROS_ALTERA_E_A_EXCECAO_POR_PESSOA_LIBERA()
    {
        var c = await Semente.ClinicaAsync("ProfPerm");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await recepcao.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Retorno", duracaoMinutos = 20 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recepcao.GetAsync("/api/tipos-consulta")).StatusCode);

        var dono = await api.ComoAsync(c.Dono.Email);
        var lib = await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes",
            new { permissao = "gerenciar_cadastros", concedida = true });
        Assert.Equal(HttpStatusCode.OK, lib.StatusCode);

        Assert.Equal(HttpStatusCode.Created,
            (await recepcao.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Retorno", duracaoMinutos = 20 })).StatusCode);
    }

    [Fact]
    public async Task TIPO_DE_CONSULTA_VALIDA_DURACAO_PRECO_E_NOME_REPETIDO()
    {
        var c = await Semente.ClinicaAsync("Tipo");
        var dono = await api.ComoAsync(c.Dono.Email);

        var primeira = await dono.PostAsJsonAsync("/api/tipos-consulta",
            new { nome = "Primeira vez", duracaoMinutos = 50, precoReferencia = 250.00m });
        Assert.Equal(HttpStatusCode.Created, primeira.StatusCode);
        var tipo = await Ler<Tipo>(primeira);
        Assert.Equal(250.00m, tipo.PrecoReferencia);

        Assert.Equal(HttpStatusCode.Conflict,
            (await dono.PostAsJsonAsync("/api/tipos-consulta", new { nome = "PRIMEIRA VEZ", duracaoMinutos = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await dono.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Curta", duracaoMinutos = 7 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await dono.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Negativa", duracaoMinutos = 30, precoReferencia = -1m })).StatusCode);

        // Desativar tira da lista padrão, mas continua consultável com incluirInativos.
        var off = await dono.PutAsJsonAsync($"/api/tipos-consulta/{tipo.Id}",
            new { nome = "Primeira vez", duracaoMinutos = 50, precoReferencia = (decimal?)null, ativo = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Empty((await dono.GetFromJsonAsync<List<Tipo>>("/api/tipos-consulta"))!);
        Assert.Single((await dono.GetFromJsonAsync<List<Tipo>>("/api/tipos-consulta?incluirInativos=true"))!);
    }

    [Fact]
    public async Task ESPECIALIDADE_DESATIVADA_NAO_ENTRA_EM_PROFISSIONAL_NOVO_MAS_FICA_COM_QUEM_JA_TINHA()
    {
        var c = await Semente.ClinicaAsync("EspOff");
        var dono = await api.ComoAsync(c.Dono.Email);
        var derma = await Ler<Esp>(await dono.PostAsJsonAsync("/api/especialidades", new { nome = "Dermatologia" }));
        var bia = await Ler<Prof>(await dono.PostAsJsonAsync("/api/profissionais",
            new { nome = "Dra. Bia", especialidadeIds = new[] { derma.Id } }));

        await dono.PutAsJsonAsync($"/api/especialidades/{derma.Id}", new { nome = "Dermatologia", ativa = false });

        var novo = await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Caio", especialidadeIds = new[] { derma.Id } });
        Assert.Equal(HttpStatusCode.BadRequest, novo.StatusCode);

        var mantem = await dono.PutAsJsonAsync($"/api/profissionais/{bia.Id}", new
        {
            nome = "Dra. Bia", duracaoPadraoMinutos = 30, cor = bia.Cor, especialidadeIds = new[] { derma.Id }, ativo = true
        });
        Assert.Equal(HttpStatusCode.OK, mantem.StatusCode);
        Assert.Single((await Ler<Prof>(mantem)).Especialidades);
    }

    [Fact]
    public async Task ISOLAMENTO_ID_DIRETO_DE_OUTRA_CLINICA_E_404_E_O_BANCO_RECUSA_LIGACAO_CRUZADA()
    {
        var a = await Semente.ClinicaAsync("IsoA");
        var b = await Semente.ClinicaAsync("IsoB");
        var donoA = await api.ComoAsync(a.Dono.Email);
        var donoB = await api.ComoAsync(b.Dono.Email);

        var espA = await Ler<Esp>(await donoA.PostAsJsonAsync("/api/especialidades", new { nome = "Pediatria" }));
        var profA = await Ler<Prof>(await donoA.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Clara" }));
        var tipoA = await Ler<Tipo>(await donoA.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Avaliação", duracaoMinutos = 30 }));

        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/profissionais/{profA.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PutAsJsonAsync($"/api/profissionais/{profA.Id}",
            new { nome = "X", duracaoPadraoMinutos = 30, cor = "#000000", ativo = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PutAsJsonAsync($"/api/tipos-consulta/{tipoA.Id}",
            new { nome = "X", duracaoMinutos = 30, ativo = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PutAsJsonAsync($"/api/especialidades/{espA.Id}",
            new { nome = "X", ativa = true })).StatusCode);
        Assert.Empty((await donoB.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!);

        // Especialidade de A num profissional de B: a API recusa…
        var profB = await Ler<Prof>(await donoB.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Davi" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await donoB.PutAsJsonAsync($"/api/profissionais/{profB.Id}",
            new { nome = "Dr. Davi", duracaoPadraoMinutos = 30, cor = profB.Cor, especialidadeIds = new[] { espA.Id }, ativo = true })).StatusCode);

        // …e o banco também, mesmo escrevendo direto: a FK composta não fecha.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO profissionais_especialidades (clinica_id, profissional_id, especialidade_id) VALUES ({b.Id}, {profB.Id}, {espA.Id})"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);

        var ex2 = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE profissionais SET usuario_id = {a.Medico.Id} WHERE id = {profB.Id}"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex2.SqlState);
    }

    [Fact]
    public async Task PRIMEIROS_PASSOS_ACENDEM_PROFISSIONAL_E_TIPO()
    {
        var c = await Semente.ClinicaAsync("PassosCad");
        var dono = await api.ComoAsync(c.Dono.Email);
        Passo Achar(Onboarding o, string codigo) => o.Passos.Single(p => p.Codigo == codigo);

        var antes = (await dono.GetFromJsonAsync<Onboarding>("/api/clinica/primeiros-passos"))!;
        Assert.False(Achar(antes, "profissional").Feito);
        Assert.False(Achar(antes, "tipo_consulta").Feito);

        await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Eli" });
        await dono.PostAsJsonAsync("/api/tipos-consulta", new { nome = "Consulta", duracaoMinutos = 30 });

        var depois = (await dono.GetFromJsonAsync<Onboarding>("/api/clinica/primeiros-passos"))!;
        Assert.True(Achar(depois, "profissional").Feito);
        Assert.True(Achar(depois, "tipo_consulta").Feito);
    }
}
