using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Tests.Infra;

namespace CareIn.Tests.Http;

/// <summary>Fase 2, bloco 6: pacientes — busca rápida (sem acento, pedaço do telefone, nono dígito,
/// CPF), cadastro com regra de entrada, elo com a conversa pela chave do telefone, papéis e
/// isolamento (o mesmo telefone em duas clínicas são dois pacientes).</summary>
[Collection("banco")]
public sealed class PacientesHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Resumo(long Id, string Nome, string? Telefone, string? DataNascimento, bool Ativo);
    private sealed record Paciente_(long Id, string Nome, string? Telefone, string? Email, string? DataNascimento, string? Cpf,
        string? Observacao, bool Ativo);
    private sealed record ConsultaP(long Id, string Inicio, string ProfissionalNome, string Estado);
    private sealed record ConversaP(long Id, string ConexaoNome);
    private sealed record Ficha(Paciente_ Paciente, List<ConsultaP> Consultas, List<ConversaP>? Conversas);
    private sealed record PacConv(long Id, string Nome);
    private sealed record ConvResumo(long Id, string Telefone, List<PacConv>? Pacientes);
    private sealed record PaginaConv(List<ConvResumo> Itens);
    private sealed record ConvDto(ConvResumo Conversa);
    private sealed record Prof(long Id);
    private sealed record Consulta(long Id, long PacienteId);

    private const string CpfValido = "529.982.247-25";

    private sealed record ResumoCtx(long Id, string Nome, string? Proxima, string? ProximaProfissional, int Faltas, bool Hoje);

    [Fact]
    public async Task LISTA_ABRE_COM_QUEM_VEM_HOJE_E_TRAZ_PROXIMA_CONSULTA_E_FALTAS()
    {
        var c = await Semente.ClinicaAsync("PacCtx");
        var dono = await api.ComoAsync(c.Dono.Email);
        var desloc = 12 - DateTime.UtcNow.Hour;
        var fuso = desloc == 0 ? "Etc/GMT" : $"Etc/GMT{(desloc > 0 ? "-" : "+")}{Math.Abs(desloc)}";
        (await dono.PutAsJsonAsync("/api/clinica", new { nome = "Clínica PacCtx", fusoHorario = fuso })).EnsureSuccessStatusCode();
        var prof = await Ler<Prof>(await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia" }), HttpStatusCode.Created);
        var ana = await Ler<Resumo>(await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Ana Antes" }), HttpStatusCode.Created);
        var zu = await Ler<Resumo>(await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Zuleica Hoje" }), HttpStatusCode.Created);
        var bia = await Ler<Resumo>(await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Bia Já Veio" }), HttpStatusCode.Created);

        var agora = DateTime.UtcNow;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.Consultas.Add(new CareIn.Core.Entidades.Consulta { ClinicaId = c.Id, ProfissionalId = prof.Id, PacienteId = zu.Id,
                Inicio = agora.AddHours(2), Fim = agora.AddHours(2).AddMinutes(30), CriadoEm = agora, AtualizadoEm = agora });
            db.Consultas.Add(new CareIn.Core.Entidades.Consulta { ClinicaId = c.Id, ProfissionalId = prof.Id, PacienteId = ana.Id,
                Inicio = agora.AddDays(-20), Fim = agora.AddDays(-20).AddMinutes(30), Estado = EstadoConsulta.Faltou, CriadoEm = agora, AtualizadoEm = agora });
            // Atendida hoje cedo: já veio, não está "vindo hoje".
            db.Consultas.Add(new CareIn.Core.Entidades.Consulta { ClinicaId = c.Id, ProfissionalId = prof.Id, PacienteId = bia.Id,
                Inicio = agora.AddHours(-2), Fim = agora.AddHours(-2).AddMinutes(30), Estado = EstadoConsulta.Atendida, CriadoEm = agora, AtualizadoEm = agora });
            await db.SaveChangesAsync();
        }

        var lista = (await dono.GetFromJsonAsync<List<ResumoCtx>>("/api/pacientes"))!;
        Assert.Equal(zu.Id, lista[0].Id);
        Assert.True(lista[0].Hoje);
        Assert.Equal("Dra. Lia", lista[0].ProximaProfissional);
        Assert.Equal(16, lista[0].Proxima!.Length);
        var a = lista.Single(x => x.Id == ana.Id);
        Assert.Equal((1, false, (string?)null), (a.Faltas, a.Hoje, a.Proxima));
        Assert.Equal((false, (string?)null), (lista[1].Hoje, lista.Single(x => x.Id == bia.Id).Proxima));
        Assert.False(lista.Single(x => x.Id == bia.Id).Hoje);

        // Com busca, a ordem é a da busca (alfabética), mas o contexto vem junto.
        var busca = (await dono.GetFromJsonAsync<List<ResumoCtx>>("/api/pacientes?busca=a"))!;
        Assert.Equal(ana.Id, busca[0].Id);
        Assert.True(busca.Single(x => x.Id == zu.Id).Hoje);

        // Filtros da recepção: só quem vem hoje; só quem já faltou (quem mais faltou primeiro).
        var soHoje = (await dono.GetFromJsonAsync<List<ResumoCtx>>("/api/pacientes?filtro=hoje"))!;
        Assert.True(soHoje.Count == 1 && soHoje[0].Id == zu.Id, string.Join(", ", soHoje.Select(x => $"{x.Id} {x.Nome} {x.Hoje}")) + " zu=" + zu.Id);
        Assert.Equal([ana.Id], (await dono.GetFromJsonAsync<List<ResumoCtx>>("/api/pacientes?filtro=faltosos"))!.Select(x => x.Id));
        Assert.Empty((await dono.GetFromJsonAsync<List<ResumoCtx>>("/api/pacientes?filtro=hoje&busca=ana"))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.GetAsync("/api/pacientes?filtro=xyz")).StatusCode);
    }

    private static async Task<T> Ler<T>(HttpResponseMessage r, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.True(r.StatusCode == esperado, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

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
    public async Task CADASTRO_E_BUSCA_RAPIDA_POR_NOME_SEM_ACENTO_TELEFONE_E_CPF()
    {
        var c = await Semente.ClinicaAsync("PacBusca");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        var julia = await Ler<Paciente_>(await recepcao.PostAsJsonAsync("/api/pacientes", new
        {
            nome = "  Júlia   Souza ", telefone = "(84) 98888-7777", email = "Julia@Exemplo.com", dataNascimento = "1990-05-20",
            cpf = CpfValido, observacao = "Prefere manhã"
        }), HttpStatusCode.Created);
        Assert.Equal("Júlia Souza", julia.Nome);
        Assert.Equal("(84) 98888-7777", julia.Telefone);
        Assert.Equal("julia@exemplo.com", julia.Email);
        Assert.Equal("529.982.247-25", julia.Cpf);
        await Ler<Paciente_>(await recepcao.PostAsJsonAsync("/api/pacientes", new { nome = "Marcos Lima" }), HttpStatusCode.Created);

        async Task<string[]> Busca(string termo) =>
            (await recepcao.GetFromJsonAsync<List<Resumo>>($"/api/pacientes?busca={Uri.EscapeDataString(termo)}"))!.Select(p => p.Nome).ToArray();
        Assert.Equal(["Júlia Souza"], await Busca("julia"));
        Assert.Equal(["Júlia Souza"], await Busca("SOUZA"));
        Assert.Equal(["Júlia Souza"], await Busca("8888-7777"));
        Assert.Equal(["Júlia Souza"], await Busca("(84) 8888-7777")); // sem o nono dígito
        Assert.Equal(["Júlia Souza"], await Busca("52998224725"));
        Assert.Empty(await Busca("100%"));
        Assert.Equal(2, (await Busca("")).Length);

        // Regras de entrada.
        Assert.Equal(HttpStatusCode.BadRequest, (await recepcao.PostAsJsonAsync("/api/pacientes", new { nome = "X", cpf = "123.456.789-00" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await recepcao.PostAsJsonAsync("/api/pacientes", new { nome = "X", telefone = "1234" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await recepcao.PostAsJsonAsync("/api/pacientes", new { nome = "X", dataNascimento = "2999-01-01" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await recepcao.PostAsJsonAsync("/api/pacientes", new { nome = " " })).StatusCode);

        // Mesmo nome e telefone: 409 (com o número escrito de outro jeito). Mesmo CPF: 409.
        Assert.Equal(HttpStatusCode.Conflict, (await recepcao.PostAsJsonAsync("/api/pacientes",
            new { nome = "júlia souza", telefone = "5584988887777" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await recepcao.PostAsJsonAsync("/api/pacientes",
            new { nome = "Outra Pessoa", cpf = "52998224725" })).StatusCode);
        // Mesmo telefone, outro nome: a família que usa o número da mãe.
        await Ler<Paciente_>(await recepcao.PostAsJsonAsync("/api/pacientes",
            new { nome = "Pedro Souza", telefone = "(84) 98888-7777" }), HttpStatusCode.Created);
        Assert.Equal(2, (await Busca("98888")).Length);
    }

    [Fact]
    public async Task DESATIVADO_SAI_DA_BUSCA_E_A_FICHA_MOSTRA_AS_CONSULTAS()
    {
        var c = await Semente.ClinicaAsync("PacFicha");
        var dono = await api.ComoAsync(c.Dono.Email);
        var prof = await Ler<Prof>(await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Ficha" }), HttpStatusCode.Created);
        await dono.PutAsJsonAsync($"/api/profissionais/{prof.Id}/grade", new { turnos = new[] { new { diaSemana = 1, inicio = "08:00", fim = "12:00" } } });
        var consulta = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = prof.Id, paciente = new { nome = "Ana Ficha", telefone = "(84) 99999-1111" }, inicio = "2030-03-11T08:00"
        }), HttpStatusCode.Created);

        // Marcar de novo com o mesmo nome e telefone reaproveita o paciente.
        var outra = await Ler<Consulta>(await dono.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = prof.Id, paciente = new { nome = "ana ficha", telefone = "5584999991111" }, inicio = "2030-03-11T09:00"
        }), HttpStatusCode.Created);
        Assert.Equal(consulta.PacienteId, outra.PacienteId);

        var ficha = await dono.GetFromJsonAsync<Ficha>($"/api/pacientes/{consulta.PacienteId}");
        Assert.Equal(["2030-03-11T08:00", "2030-03-11T09:00"], ficha!.Consultas.Select(x => x.Inicio));
        Assert.All(ficha.Consultas, x => Assert.Equal("Dra. Ficha", x.ProfissionalNome));

        var alterado = await Ler<Paciente_>(await dono.PutAsJsonAsync($"/api/pacientes/{consulta.PacienteId}",
            new { nome = "Ana Ficha", telefone = "(84) 99999-1111", ativo = false }));
        Assert.False(alterado.Ativo);
        Assert.Empty((await dono.GetFromJsonAsync<List<Resumo>>("/api/pacientes?busca=ana"))!);
        Assert.Single((await dono.GetFromJsonAsync<List<Resumo>>("/api/pacientes?busca=ana&inativos=true"))!);
        Assert.Equal(2, (await dono.GetFromJsonAsync<Ficha>($"/api/pacientes/{consulta.PacienteId}"))!.Consultas.Count);
    }

    [Fact]
    public async Task CONVERSA_E_PACIENTE_SE_ACHAM_PELA_CHAVE_DO_TELEFONE()
    {
        var c = await Semente.ClinicaAsync("PacConversa");
        var conversa = await ConversaAsync(c.Id, "5584988887777");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        var antes = await recepcao.GetFromJsonAsync<ConvDto>($"/api/conversas/{conversa}");
        Assert.Empty(antes!.Conversa.Pacientes!);

        // Cadastrado com o número SEM o nono dígito: mesma chave, mesma pessoa.
        var p = await Ler<Paciente_>(await recepcao.PostAsJsonAsync("/api/pacientes",
            new { nome = "Júlia Souza", telefone = "(84) 8888-7777" }), HttpStatusCode.Created);

        var lista = await recepcao.GetFromJsonAsync<PaginaConv>("/api/conversas");
        Assert.Equal([p.Id], lista!.Itens.Single(i => i.Id == conversa).Pacientes!.Select(x => x.Id));
        var aberta = await recepcao.GetFromJsonAsync<ConvDto>($"/api/conversas/{conversa}");
        Assert.Equal("Júlia Souza", Assert.Single(aberta!.Conversa.Pacientes!).Nome);

        var ficha = await recepcao.GetFromJsonAsync<Ficha>($"/api/pacientes/{p.Id}");
        Assert.Equal([conversa], ficha!.Conversas!.Select(x => x.Id));

        // O médico vê o paciente, mas não as conversas (decisão da Fase 1), nem cadastra.
        var medico = await api.ComoAsync(c.Medico.Email);
        Assert.Null((await medico.GetFromJsonAsync<Ficha>($"/api/pacientes/{p.Id}"))!.Conversas);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PostAsJsonAsync("/api/pacientes", new { nome = "Médico Cadastra" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.PutAsJsonAsync($"/api/pacientes/{p.Id}", new { nome = "X" })).StatusCode);
    }

    [Fact]
    public async Task MESMO_TELEFONE_EM_DUAS_CLINICAS_SAO_DOIS_PACIENTES_SEM_VAZAMENTO()
    {
        var a = await Semente.ClinicaAsync("PacIsoA");
        var b = await Semente.ClinicaAsync("PacIsoB");
        var donoA = await api.ComoAsync(a.Dono.Email);
        var donoB = await api.ComoAsync(b.Dono.Email);
        var conversaB = await ConversaAsync(b.Id, "5584988887777");

        var pa = await Ler<Paciente_>(await donoA.PostAsJsonAsync("/api/pacientes",
            new { nome = "Júlia Souza", telefone = "(84) 98888-7777", cpf = CpfValido }), HttpStatusCode.Created);

        // B não vê, não lê, não altera; e a conversa de B com o mesmo número não acha o paciente de A.
        Assert.Empty((await donoB.GetFromJsonAsync<List<Resumo>>("/api/pacientes?busca=julia"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/pacientes/{pa.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PutAsJsonAsync($"/api/pacientes/{pa.Id}", new { nome = "Roubada" })).StatusCode);
        Assert.Empty((await donoB.GetFromJsonAsync<ConvDto>($"/api/conversas/{conversaB}"))!.Conversa.Pacientes!);

        // B cadastra a mesma pessoa (mesmo telefone, mesmo CPF): é outro paciente, da B.
        var pb = await Ler<Paciente_>(await donoB.PostAsJsonAsync("/api/pacientes",
            new { nome = "Júlia Souza", telefone = "(84) 98888-7777", cpf = CpfValido }), HttpStatusCode.Created);
        Assert.NotEqual(pa.Id, pb.Id);
        Assert.Equal([pb.Id], (await donoB.GetFromJsonAsync<ConvDto>($"/api/conversas/{conversaB}"))!.Conversa.Pacientes!.Select(x => x.Id));
        Assert.Equal([pa.Id], (await donoA.GetFromJsonAsync<List<Resumo>>("/api/pacientes?busca=julia"))!.Select(x => x.Id));
    }
}
