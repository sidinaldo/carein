using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Infra.Servicos;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== IMPLANTAÇÃO, ETAPA 2: DO CADASTRO À PRIMEIRA CONSULTA =====================
/// Quem atende entra em lote com o acesso decidido linha a linha, a semana sugerida preenche a agenda, e a
/// consulta de teste prova que funciona sem contar nas métricas. Lista com erro não grava nada, lista
/// repetida não duplica, e o operador vê onde cada clínica parou sem ver paciente.
/// ====================================================================================================</summary>
[Collection("banco")]
public sealed class ImplantacaoGuiadaHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id, string Nome, long? UsuarioId, int DuracaoPadraoMinutos);
    private sealed record Metricas(int Consultas, int LembretesEnviados);
    private sealed record Pessoa(long Id, string Email, string Papel);
    private sealed record Turno(int DiaSemana, string Inicio, string Fim);
    private sealed record Grade(List<Turno> Turnos);
    private sealed record Feriado(string Data, string Nome);
    private sealed record Passo(string Codigo, bool Feito);
    private sealed record Parada(int Feitos, int Total, string? Passo, int? ParadaHaDias, List<Passo> Passos);
    private sealed record LinhaOperador(long Id, Parada Implantacao);

    private static readonly object[] SemanaUtil =
        Enumerable.Range(1, 5).Select(d => (object)new { diaSemana = d, inicio = "08:00", fim = "12:00" }).ToArray();

    private async Task<(long Id, HttpClient Dono)> CriarAsync(string? tipo = "consultorio_medico", string[]? areas = null)
    {
        var s = Guid.NewGuid().ToString("N")[..8];
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var criada = await new ServicoCadastro(db, TimeProvider.System).CriarClinicaAsync(
            new NovaClinica("Clínica Guiada", $"guiada-{s}", null, "Dona Guiada", $"dona.{s}@teste.local", Semente.SenhaPadrao, tipo, areas), null, default);
        return (criada.ClinicaId, await api.ComoAsync($"dona.{s}@teste.local"));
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

    private static async Task<ConferenciaQuemAtende> LerTextoAsync(HttpClient dono, string texto) =>
        await Ler<ConferenciaQuemAtende>(await dono.PostAsync("/api/implantacao/quem-atende/ler", new MultipartFormDataContent { { new StringContent(texto), "texto" } }));

    private static Task<HttpResponseMessage> EnviarArquivoAsync(HttpClient dono, byte[] bytes, string nome) =>
        dono.PostAsync("/api/implantacao/quem-atende/ler", new MultipartFormDataContent { { new ByteArrayContent(bytes), "arquivo", nome } });

    private static Task<HttpResponseMessage> GravarAsync(HttpClient dono, IEnumerable<LinhaQuemAtende> linhas) =>
        dono.PostAsJsonAsync("/api/implantacao/quem-atende", new { linhas });

    private static async Task<List<Prof>> ProfissionaisAsync(HttpClient dono) => (await dono.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!;
    private static async Task<GuiaDaImplantacao> GuiaAsync(HttpClient dono) => (await dono.GetFromJsonAsync<GuiaDaImplantacao>("/api/implantacao/guia"))!;

    private static async Task<long> ComHorarioAsync(HttpClient dono, string nome = "Dra. Ana")
    {
        await Ler<QuemAtendeGravado>(await GravarAsync(dono, [new(nome)]));
        var id = (await ProfissionaisAsync(dono)).Single(p => p.Nome == nome).Id;
        await Ler<SemanaAplicada>(await dono.PutAsJsonAsync("/api/implantacao/semana", new { turnos = SemanaUtil, profissionais = new[] { new { profissionalId = id } } }));
        return id;
    }

    private static async Task ConectarAsync(long clinica, bool lembretes)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var x = new Conexao { ClinicaId = clinica, Nome = "Recepção", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado };
        db.Conexoes.Add(x);
        await db.SaveChangesAsync();
        db.ConfiguracoesLembretes.Add(new ConfiguracaoLembretes { ClinicaId = clinica, Ativo = lembretes, ConexaoId = x.Id, AtualizadoEm = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    public static TheoryData<string, string[]?> Tipos => new()
    {
        { "consultorio_medico", null }, { "odontologia", null }, { "psicologia", null }, { "fisioterapia", null }, { "nutricao", null },
        { "estetica", null }, { "multiprofissional", ["psicologia", "nutricao"] }, { "outro", null }
    };

    /// <summary>O critério de pronto: cada tipo, da criação à primeira consulta, só pelos passos da tela.</summary>
    [Theory, MemberData(nameof(Tipos))]
    public async Task CADA_TIPO_VAI_DA_CRIACAO_A_PRIMEIRA_CONSULTA(string tipo, string[]? areas)
    {
        var (id, dono) = await CriarAsync(tipo, areas);
        await ComHorarioAsync(dono);
        await ConectarAsync(id, lembretes: true);
        var teste = await Ler<ConsultaDeTesteDto>(await dono.PostAsJsonAsync("/api/implantacao/teste", new { telefone = "(84) 99911-2233", enviarLembrete = true }));
        Assert.Equal("Dra. Ana", teste.ProfissionalNome);
        Assert.NotNull(teste.Lembrete);
        var guia = await GuiaAsync(dono);
        Assert.True(guia.Passos.Single(p => p.Codigo == "consulta_teste").Feito);
        Assert.Equal(["tipo_consulta", "dados_clinica", "profissional", "grade", "whatsapp", "contatos", "agenda_marcada", "equipe", "consulta_teste"], guia.Passos.Select(p => p.Codigo));
        // Falta só o telefone da clínica: a recepção é opcional e não segura a conclusão.
        Assert.Equal("dados_clinica", Assert.Single(guia.Passos, p => !p.Feito && !p.Opcional).Codigo);
        Assert.False(guia.Concluido);
        Assert.NotNull(guia.TipoNome);
    }

    // ==================================================================== quem atende
    [Fact]
    public async Task LISTA_COLADA_CRIA_QUEM_ATENDE_COM_ACESSO_E_REPETIR_NAO_DUPLICA()
    {
        var (_, dono) = await CriarAsync();
        var s = Guid.NewGuid().ToString("N")[..6];
        var texto = "Nome\tEspecialidade\tCRM\tTempo\tE-mail\tPapel\tSala\n" +
                    $"Dra. Ana Lima\tCardiologia, Reumatologia {s}\tCRM 1234\t40 min\tAna.{s}@teste.local\tmédica\t3\n" +
                    "Dr. Beto\tCardiologia\t\t\t\t\t1\n";
        var c = await LerTextoAsync(dono, texto);
        Assert.Equal((2, 0, 0), (c.Novos, c.JaCadastrados, c.ComErro));
        Assert.Equal(["Sala"], c.ColunasIgnoradas);
        Assert.Contains($"Reumatologia {s}", c.EspecialidadesNovas);
        Assert.Equal(("convite", "medico"), (c.Linhas[0].Linha.Acesso, c.Linhas[0].Linha.Papel));
        Assert.Equal("sem", c.Linhas[1].Linha.Acesso);
        Assert.Empty(await ProfissionaisAsync(dono));   // ler não grava

        var g = await Ler<QuemAtendeGravado>(await GravarAsync(dono, c.Linhas.Select(l => l.Linha)));
        Assert.Equal(2, g.Criados);
        var convite = Assert.Single(g.Convites);
        Assert.Equal($"ana.{s}@teste.local", convite.Email);
        var profs = await ProfissionaisAsync(dono);
        Assert.Equal(convite.UsuarioId, profs.Single(p => p.Nome == "Dra. Ana Lima").UsuarioId);
        Assert.Equal((40, 30), (profs.Single(p => p.Nome == "Dra. Ana Lima").DuracaoPadraoMinutos, profs.Single(p => p.Nome == "Dr. Beto").DuracaoPadraoMinutos));
        Assert.Null(profs.Single(p => p.Nome == "Dr. Beto").UsuarioId);
        // O convite funciona: a pessoa cria a senha e entra no papel escolhido.
        (await api.CreateClient().PostAsJsonAsync("/api/convite/aceitar", new { token = convite.Token, senha = Semente.SenhaPadrao })).EnsureSuccessStatusCode();
        Assert.Equal("medico", (await (await api.LoginAsync(convite.Email, Semente.SenhaPadrao)).Content.ReadFromJsonAsync<RespostaTokenTeste>())!.Usuario.Papel);

        var de_novo = await LerTextoAsync(dono, texto);
        Assert.Equal((0, 2, 0), (de_novo.Novos, de_novo.JaCadastrados, de_novo.ComErro));
        var outra = await Ler<QuemAtendeGravado>(await GravarAsync(dono, de_novo.Linhas.Select(l => l.Linha)));
        Assert.Equal((0, 2), (outra.Criados, outra.JaCadastrados));
        Assert.Empty(outra.Convites);
        Assert.Equal(2, (await ProfissionaisAsync(dono)).Count);
    }

    [Fact]
    public async Task UMA_LINHA_COM_ERRO_E_NADA_E_GRAVADO()
    {
        var (_, dono) = await CriarAsync();
        var outra = await Semente.ClinicaAsync("GuiaEmail");
        LinhaQuemAtende[] linhas =
        [
            new("Dra. Certa", "Especialidade Que Não Existia"), new(""), new("Dr. Tempo", Duracao: "33"),
            new("Dr. Sem Email", Acesso: "convite"), new("Dr. Email Ruim", Email: "ana@", Acesso: "convite"),
            new("Dr. Alheio", Email: outra.Medico.Email, Acesso: "convite"), new("dra. certa"),
            new("Dr. Papel", Email: "papel@teste.local", Acesso: "convite", Papel: "chefe")
        ];
        var c = await Ler<ConferenciaQuemAtende>(await dono.PostAsJsonAsync("/api/implantacao/quem-atende/conferir", new { linhas }));
        Assert.Equal((1, 7), (c.Novos, c.ComErro));
        Assert.Equal(["nome", "duracao", "email", "email", "email", "nome", "papel"], c.Linhas.Skip(1).Select(l => Assert.Single(l.Erros).Key));
        Assert.DoesNotContain(outra.Slug, c.Linhas[5].Erros["email"]);

        await RecusaAsync(await GravarAsync(dono, linhas), HttpStatusCode.BadRequest, "Nada foi gravado");
        Assert.Empty(await ProfissionaisAsync(dono));
        Assert.DoesNotContain("Especialidade Que Não Existia", await dono.GetStringAsync("/api/especialidades"));
    }

    [Fact]
    public async Task O_LOGIN_DA_DONA_E_O_DE_QUEM_JA_E_DA_EQUIPE_SAO_LIGADOS_SEM_CONVITE_NOVO()
    {
        var c = await Semente.ClinicaAsync("GuiaLogin");
        var dono = await api.ComoAsync(c.Dono.Email);
        var g = await Ler<QuemAtendeGravado>(await GravarAsync(dono, [new("Dra. Dona", Acesso: "meu"), new("Dr. Equipe", Email: c.Medico.Email, Acesso: "convite")]));
        Assert.Empty(g.Convites);
        var profs = await ProfissionaisAsync(dono);
        Assert.Equal(c.Dono.Id, profs.Single(p => p.Nome == "Dra. Dona").UsuarioId);
        Assert.Equal(c.Medico.Id, profs.Single(p => p.Nome == "Dr. Equipe").UsuarioId);
        // Um login, um profissional.
        var de_novo = await Ler<ConferenciaQuemAtende>(await dono.PostAsJsonAsync("/api/implantacao/quem-atende/conferir",
            new { linhas = new LinhaQuemAtende[] { new("Outra", Acesso: "meu"), new("Outro", Email: c.Medico.Email, Acesso: "convite") } }));
        Assert.Equal(2, de_novo.ComErro);
    }

    [Fact]
    public async Task O_LIMITE_DO_PLANO_BARRA_A_LISTA_INTEIRA_E_NAO_FALA_DE_VALOR()
    {
        var (id, dono) = await CriarAsync();
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var plano = new Plano { Codigo = $"t{Guid.NewGuid():N}"[..12], Nome = "Plano de Teste", LimiteProfissionais = 2, Ativo = false };
            db.Planos.Add(plano);
            await db.SaveChangesAsync();
            await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.PlanoId, plano.Id));
        }
        LinhaQuemAtende[] tres = [new("Um"), new("Dois"), new("Três")];
        var c = await Ler<ConferenciaQuemAtende>(await dono.PostAsJsonAsync("/api/implantacao/quem-atende/conferir", new { linhas = tres }));
        Assert.Equal((2, 0), (c.Limite.Limite, c.Limite.Ativos));
        Assert.Contains("cabem mais 2", c.Impedimento);
        Assert.DoesNotContain("R$", c.Impedimento);
        await RecusaAsync(await GravarAsync(dono, tres), HttpStatusCode.Conflict, "Nada foi gravado");
        Assert.Empty(await ProfissionaisAsync(dono));
        Assert.Equal(2, (await Ler<QuemAtendeGravado>(await GravarAsync(dono, tres.Take(2)))).Criados);
    }

    [Fact]
    public async Task PLANILHA_DO_EXCEL_E_CSV_ANTIGO_SAO_LIDOS_E_ARQUIVO_ERRADO_E_RECUSADO()
    {
        var (_, dono) = await CriarAsync();
        var x = await Ler<ConferenciaQuemAtende>(await EnviarArquivoAsync(dono, Planilha(["Nome", "Especialidade", "Duração"], ["Dra. Márcia", "Cardiologia", "45"]), "medicos.xlsx"));
        Assert.Equal(("Dra. Márcia", "45"), (Assert.Single(x.Linhas).Linha.Nome, x.Linhas[0].Linha.Duracao));
        // CSV salvo pelo Excel em português: ponto e vírgula, sem UTF-8.
        var csv = await Ler<ConferenciaQuemAtende>(await EnviarArquivoAsync(dono, Encoding.Latin1.GetBytes("Médico;Especialidade\r\nDr. João;\"Clínica; Dor\"\r\n"), "medicos.csv"));
        Assert.Equal(("Dr. João", "Clínica, Dor"), (Assert.Single(csv.Linhas).Linha.Nome, csv.Linhas[0].Linha.Especialidades));

        Assert.Equal(HttpStatusCode.BadRequest, (await EnviarArquivoAsync(dono, "%PDF-1.4 nada"u8.ToArray(), "medicos.pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EnviarArquivoAsync(dono, [0x50, 0x4B, 3, 4, 9, 9], "quebrado.xlsx")).StatusCode);
        await RecusaAsync(await dono.PostAsync("/api/implantacao/quem-atende/ler", new MultipartFormDataContent { { new StringContent("CRM;Especialidade\n1;Dor"), "texto" } }),
            HttpStatusCode.BadRequest, "Nome");
    }

    private static byte[] Planilha(params string[][] linhas)
    {
        using var m = new MemoryStream();
        using (var zip = new ZipArchive(m, ZipArchiveMode.Create, true))
        {
            void Parte(string nome, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(nome).Open());
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + xml);
            }
            const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Parte("xl/workbook.xml", $"<workbook xmlns=\"{Ns}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"A\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Parte("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Parte("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{Ns}\"><sheetData>" + string.Concat(linhas.Select((l, i) =>
                $"<row r=\"{i + 1}\">" + string.Concat(l.Select((v, j) => $"<c r=\"{(char)('A' + j)}{i + 1}\" t=\"inlineStr\"><is><t>{v}</t></is></c>")) + "</row>")) + "</sheetData></worksheet>");
        }
        return m.ToArray();
    }

    // ==================================================================== semana sugerida
    [Fact]
    public async Task SEMANA_VALE_PARA_QUEM_FOI_MARCADO_COM_EXCECAO_E_FERIADO_DA_CIDADE()
    {
        var (_, dono) = await CriarAsync();
        await Ler<QuemAtendeGravado>(await GravarAsync(dono, [new("Ana"), new("Beto"), new("Caio")]));
        var s = (await dono.GetFromJsonAsync<SemanaSugerida>("/api/implantacao/semana"))!;
        Assert.Equal([1, 2, 3, 4, 5], s.Turnos.Select(t => t.DiaSemana).Distinct());
        Assert.Equal(6, Assert.Single(s.Sabado).DiaSemana);
        Assert.False(s.TemNacionais);
        long Id(string nome) => s.Profissionais.Single(p => p.Nome == nome).Id;

        var pedido = new
        {
            turnos = s.Turnos.Concat(s.Sabado),
            profissionais = new object[] { new { profissionalId = Id("Ana") }, new { profissionalId = Id("Beto"), turnos = new[] { new { diaSemana = 2, inicio = "13:00", fim = "19:00" } } } },
            feriadosNacionais = true, feriadosMunicipais = new[] { new { dia = 21, mes = 11, nome = "Padroeira" } }
        };
        var r = await Ler<SemanaAplicada>(await dono.PutAsJsonAsync("/api/implantacao/semana", pedido));
        Assert.Equal(2, r.Profissionais);
        Assert.Equal(11, (await dono.GetFromJsonAsync<Grade>($"/api/profissionais/{Id("Ana")}/grade"))!.Turnos.Count);
        Assert.Equal(new Turno(2, "13:00", "19:00"), Assert.Single((await dono.GetFromJsonAsync<Grade>($"/api/profissionais/{Id("Beto")}/grade"))!.Turnos));
        Assert.Empty((await dono.GetFromJsonAsync<Grade>($"/api/profissionais/{Id("Caio")}/grade"))!.Turnos);
        var depois = (await dono.GetFromJsonAsync<SemanaSugerida>("/api/implantacao/semana"))!;
        Assert.True(depois.TemNacionais);
        Assert.Contains(depois.Feriados, f => f.Nome == "Padroeira" && f.Data.EndsWith("-11-21"));
        // Caio ainda não tem horário: o passo não se dá por feito.
        Assert.False((await GuiaAsync(dono)).Passos.Single(p => p.Codigo == "grade").Feito);
        // Repetir não duplica feriado.
        Assert.Equal(0, (await Ler<SemanaAplicada>(await dono.PutAsJsonAsync("/api/implantacao/semana", pedido))).FeriadosCriados);
    }

    [Fact]
    public async Task SEMANA_INVALIDA_NAO_MUDA_NADA_E_PROFISSIONAL_DE_OUTRA_CLINICA_NAO_EXISTE()
    {
        var (_, dono) = await CriarAsync();
        var (_, vizinho) = await CriarAsync();
        var ana = await ComHorarioAsync(dono);
        var alheio = await ComHorarioAsync(vizinho, "Dr. Vizinho");
        var novo = new[] { new { diaSemana = 3, inicio = "09:00", fim = "10:00" } };
        async Task<HttpStatusCode> Aplicar(params object[] profissionais) => (await dono.PutAsJsonAsync("/api/implantacao/semana",
            new { turnos = novo, profissionais, feriadosNacionais = true })).StatusCode;
        Assert.Equal(HttpStatusCode.NotFound, await Aplicar(new { profissionalId = ana }, new { profissionalId = alheio }));
        Assert.Equal(HttpStatusCode.BadRequest, await Aplicar(new { profissionalId = ana, turnos = new[] { new { diaSemana = 3, inicio = "10:00", fim = "09:00" } } }));
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync("/api/implantacao/semana",
            new { turnos = novo, profissionais = new[] { new { profissionalId = ana } }, feriadosMunicipais = new[] { new { dia = 31, mes = 2, nome = "Impossível" } } })).StatusCode);
        Assert.Equal(5, (await dono.GetFromJsonAsync<Grade>($"/api/profissionais/{ana}/grade"))!.Turnos.Count);
        Assert.Empty((await dono.GetFromJsonAsync<SemanaSugerida>("/api/implantacao/semana"))!.Feriados);
    }

    // ==================================================================== consulta de teste
    [Fact]
    public async Task CONSULTA_DE_TESTE_FICA_FORA_DAS_METRICAS_E_SE_APAGA_SEM_DEIXAR_RASTRO_NA_AGENDA()
    {
        var (id, dono) = await CriarAsync();
        var ana = await ComHorarioAsync(dono);
        // Sem WhatsApp: pode marcar, não pode prometer o lembrete.
        await RecusaAsync(await dono.PostAsJsonAsync("/api/implantacao/teste", new { telefone = "84999112233", enviarLembrete = true }), HttpStatusCode.Conflict, "não sairia");
        await RecusaAsync(await dono.PostAsJsonAsync("/api/implantacao/teste", new { telefone = "" }), HttpStatusCode.BadRequest, "DDD");
        Assert.Null((await GuiaAsync(dono)).Teste);
        await ConectarAsync(id, lembretes: true);

        var t = await Ler<ConsultaDeTesteDto>(await dono.PostAsJsonAsync("/api/implantacao/teste", new { telefone = "84999112233", profissionalId = ana, enviarLembrete = true }));
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            Assert.True(await db.Lembretes.IgnoreQueryFilters().AnyAsync(l => l.ClinicaId == id && l.ConsultaId == t.ConsultaId && l.Tipo == TipoLembrete.D1 && l.AgendadoPara <= DateTime.UtcNow));
        await RecusaAsync(await dono.PostAsJsonAsync("/api/implantacao/teste", new { telefone = "84999112233" }), HttpStatusCode.Conflict, "Já existe");

        // Aparece na agenda com o selo e não aparece nos números.
        Assert.Contains("\"teste\":true", await dono.GetStringAsync($"/api/consultas/{t.ConsultaId}"));
        var dia = t.Inicio[..10];
        Assert.Equal(0, (await dono.GetFromJsonAsync<Metricas>($"/api/painel/metricas?de={dia}&ate={dia}"))!.Consultas);

        // Cancelar o teste não abre vaga para paciente de verdade; apagar leva tudo junto.
        Assert.Equal(HttpStatusCode.NoContent, (await dono.DeleteAsync("/api/implantacao/teste")).StatusCode);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            Assert.False(await db.Pacientes.IgnoreQueryFilters().AnyAsync(p => p.ClinicaId == id));
            Assert.False(await db.Consultas.IgnoreQueryFilters().AnyAsync(p => p.ClinicaId == id));
            Assert.False(await db.Lembretes.IgnoreQueryFilters().AnyAsync(p => p.ClinicaId == id));
            Assert.False(await db.Vagas.IgnoreQueryFilters().AnyAsync(p => p.ClinicaId == id));
        }
        var guia = await GuiaAsync(dono);
        Assert.Null(guia.Teste);
        Assert.True(guia.Passos.Single(p => p.Codigo == "consulta_teste").Feito);
        Assert.Equal(HttpStatusCode.NotFound, (await dono.DeleteAsync("/api/implantacao/teste")).StatusCode);
    }

    [Fact]
    public async Task TESTE_REMARCADO_E_CANCELADO_TAMBEM_SE_APAGA_E_O_DA_VIZINHA_FICA()
    {
        var (id, dono) = await CriarAsync();
        var (idVizinha, vizinha) = await CriarAsync();
        var ana = await ComHorarioAsync(dono);
        await ComHorarioAsync(vizinha);
        var t = await Ler<ConsultaDeTesteDto>(await dono.PostAsJsonAsync("/api/implantacao/teste", new { telefone = "84999112233" }));
        await Ler<ConsultaDeTesteDto>(await vizinha.PostAsJsonAsync("/api/implantacao/teste", new { telefone = "84999112233" }));
        (await dono.PostAsJsonAsync($"/api/consultas/{t.ConsultaId}/remarcar", new { profissionalId = ana, inicio = t.Inicio[..11] + "10:00" })).EnsureSuccessStatusCode();
        var nova = (await GuiaAsync(dono)).Teste!;
        Assert.NotEqual(t.ConsultaId, nova.ConsultaId);
        (await dono.PostAsJsonAsync($"/api/consultas/{nova.ConsultaId}/estado", new { estado = "cancelada" })).EnsureSuccessStatusCode();
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.False(await db.Vagas.IgnoreQueryFilters().AnyAsync(p => p.ClinicaId == id));
        Assert.Equal(HttpStatusCode.NoContent, (await dono.DeleteAsync("/api/implantacao/teste")).StatusCode);
        Assert.False(await db.Consultas.IgnoreQueryFilters().AnyAsync(p => p.ClinicaId == id));
        Assert.True(await db.Consultas.IgnoreQueryFilters().AnyAsync(p => p.ClinicaId == idVizinha));
    }

    // ==================================================================== quem pode, e o operador
    [Fact]
    public async Task SO_O_DONO_IMPLANTA()
    {
        var c = await Semente.ClinicaAsync("GuiaPapel");
        foreach (var email in new[] { c.Recepcionista.Email, c.Medico.Email })
        {
            var quem = await api.ComoAsync(email);
            Assert.Equal(HttpStatusCode.Forbidden, (await quem.GetAsync("/api/implantacao/guia")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await GravarAsync(quem, [new("Intruso")])).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await quem.GetAsync("/api/implantacao/semana")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await quem.DeleteAsync("/api/implantacao/teste")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/implantacao/guia")).StatusCode);
    }

    [Fact]
    public async Task OPERADOR_VE_ONDE_A_CLINICA_PAROU_E_HA_QUANTOS_DIAS_SEM_VER_PACIENTE()
    {
        var (id, _) = await CriarAsync();
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            // Tudo o que foi feito, há 6 dias (a trilha só recebe inserções: os eventos nascem com a data).
            var antes = DateTime.UtcNow.AddDays(-6);
            await db.Clinicas.IgnoreQueryFilters().Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.CriadoEm, antes));
            await db.TiposConsulta.IgnoreQueryFilters().Where(c => c.ClinicaId == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.CriadoEm, antes));
            var prof = new Profissional { ClinicaId = id, Nome = "Dra. Ana", Cor = "#336699", CriadoEm = antes, AtualizadoEm = antes };
            var pac = new Paciente { ClinicaId = id, Nome = Paciente.NomeDeTeste, Telefone = "5584999112233", Teste = true, CriadoEm = antes, AtualizadoEm = antes };
            db.AddRange(prof, pac);
            await db.SaveChangesAsync();
            db.AddRange(
                new GradeTurno { ClinicaId = id, ProfissionalId = prof.Id, DiaSemana = 1, Inicio = new TimeOnly(8, 0), Fim = new TimeOnly(12, 0) },
                new EventoAcesso { ClinicaId = id, Acao = AcoesTrilha.GradeAlterada, Alvo = $"profissional:{prof.Id}", Quando = antes },
                new Consulta { ClinicaId = id, ProfissionalId = prof.Id, PacienteId = pac.Id, Inicio = antes, Fim = antes.AddMinutes(30), CriadoEm = antes, AtualizadoEm = antes });
            await db.SaveChangesAsync();
        }
        var p = new HttpRequestMessage(HttpMethod.Get, "/api/admin/operador/clinicas");
        p.Headers.Add("X-Chave-Admin", ApiDeTeste.ChaveAdmin);
        var r = await api.CreateClient().SendAsync(p);
        var texto = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain(Paciente.NomeDeTeste, texto);
        Assert.DoesNotContain("99911", texto);
        var linha = System.Text.Json.JsonSerializer.Deserialize<List<LinhaOperador>>(texto, System.Text.Json.JsonSerializerOptions.Web)!.Single(x => x.Id == id);
        Assert.Equal((4, 6, "Telefone da clínica", 6), (linha.Implantacao.Feitos, linha.Implantacao.Total, linha.Implantacao.Passo, linha.Implantacao.ParadaHaDias));
    }
}
