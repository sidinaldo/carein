using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Midia;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>Conversas, templates e mídia pela API: quem atende (dono e recepcionista) vê a caixa, o
/// médico não; a recusa sai como `{ "erro" }`; o de outra clínica é 404; o download é anexo, sem cache
/// e sem adivinhar tipo; templates são do dono e só com o oficial liberado.</summary>
[Collection("banco")]
public sealed class ConversasHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Cenario(Semente.ClinicaSemeada Clinica, long ConversaQr, long ConversaOficial, long Foto);

    private static async Task<Cenario> CenarioAsync(string marca)
    {
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var qr = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution,
            InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado
        };
        var oficial = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Oficial", Canal = CanalWhatsapp.CloudApi,
            InstanceName = $"cloud-{Guid.NewGuid():N}", PhoneNumberId = Guid.NewGuid().ToString("N"),
            WabaId = "waba-" + Guid.NewGuid().ToString("N")[..8],
            AccessTokenCifrado = CifraDeTeste.Cifra.Cifrar("token", FinalidadeSegredo.AccessToken),
            AppSecretCifrado = CifraDeTeste.Cifra.Cifrar("segredo", FinalidadeSegredo.AppSecret),
            VerifyToken = Guid.NewGuid().ToString("N"), Status = StatusConexao.Conectado
        };
        db.Conexoes.AddRange(qr, oficial);
        await db.SaveChangesAsync();

        Conversa Conversa(Conexao x) => new()
        {
            ClinicaId = clinica.Id, ConexaoId = x.Id, Telefone = "5584988887777",
            TelefoneChave = CanonicalizadorTelefone.Chave("5584988887777"), NomePerfil = "Maria",
            UltimaEntradaEm = DateTime.UtcNow.AddMinutes(-10), UltimaMensagemEm = DateTime.UtcNow.AddMinutes(-10),
            CriadoEm = DateTime.UtcNow
        };
        var cq = Conversa(qr);
        var co = Conversa(oficial);
        db.Conversas.AddRange(cq, co);
        await db.SaveChangesAsync();

        // Uma foto já baixada, no armazenamento privado que a API usa.
        var foto = new Mensagem
        {
            ClinicaId = clinica.Id, ConversaId = cq.Id, ConexaoId = qr.Id, InstanceName = qr.InstanceName,
            Direcao = DirecaoMensagem.Entrada, WaMessageId = "F-" + Guid.NewGuid().ToString("N"), Texto = "o exame",
            TipoMidia = TipoMidia.Imagem, MidiaMime = "image/jpeg", CriadoEm = DateTime.UtcNow.AddMinutes(-10),
            GravadaEm = DateTime.UtcNow
        };
        db.Mensagens.Add(foto);
        await db.SaveChangesAsync();
        var chave = await new ArmazenamentoMidiaEmDisco(new OpcoesMidia { Pasta = ApiDeTeste.PastaMidia })
            .GravarAsync(clinica.Id, DateTime.UtcNow, MidiaDeTeste.Jpeg, default);
        db.Midias.Add(new ArquivoMidia
        {
            ClinicaId = clinica.Id, MensagemId = foto.Id, Estado = EstadoMidia.Baixada, Mime = "image/jpeg",
            TamanhoBytes = MidiaDeTeste.Jpeg.Length, Sha256 = new string('0', 64), Chave = chave,
            CriadoEm = DateTime.UtcNow, BaixadaEm = DateTime.UtcNow, ExpiraEm = DateTime.UtcNow.AddDays(30)
        });
        await db.SaveChangesAsync();

        return new Cenario(clinica, cq.Id, co.Id, foto.Id);
    }

    [Fact]
    public async Task BUSCA_POR_NOME_DO_PACIENTE_OU_TELEFONE_E_DIZ_QUAL_AGUARDA_HA_MAIS_TEMPO()
    {
        var c = await CenarioAsync("HttpConvBusca");
        var dono = await api.ComoAsync(c.Clinica.Dono.Email);
        // A conversa do QR fica com o paciente "Joaquim Antônio" pelo número; a oficial espera há mais tempo.
        (await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Joaquim Antônio", telefone = "(84) 98888-7777" })).EnsureSuccessStatusCode();
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            await db.Conversas.IgnoreQueryFilters().Where(x => x.Id == c.ConversaQr)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.AguardandoDesde, DateTime.UtcNow.AddMinutes(-5)));
            await db.Conversas.IgnoreQueryFilters().Where(x => x.Id == c.ConversaOficial)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.AguardandoDesde, DateTime.UtcNow.AddMinutes(-40))
                    .SetProperty(x => x.Telefone, "5584977776666").SetProperty(x => x.TelefoneChave, CanonicalizadorTelefone.Chave("5584977776666")));
        }

        async Task<List<long>> Busca(string termo)
        {
            var p = await dono.GetFromJsonAsync<JsonElement>("/api/conversas?busca=" + Uri.EscapeDataString(termo));
            return p.GetProperty("itens").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToList();
        }
        Assert.Equal([c.ConversaQr], await Busca("joaquim antonio"));
        Assert.Equal([c.ConversaOficial], await Busca("7776"));
        Assert.Equal([c.ConversaOficial], await Busca("84 97777-6666"));
        Assert.Equal(2, (await Busca("mari")).Count);
        Assert.Empty(await Busca("ninguém"));

        var lista = await dono.GetFromJsonAsync<JsonElement>("/api/conversas?busca=joaquim");
        Assert.Equal(2, lista.GetProperty("aguardando").GetInt32());
        Assert.Equal(c.ConversaOficial, lista.GetProperty("aguardandoMaisAntiga").GetInt64());
    }

    [Fact]
    public async Task A_CAIXA_E_DE_QUEM_ATENDE_E_O_MEDICO_NAO_ENTRA()
    {
        var c = await CenarioAsync("HttpConvPapel");

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/conversas")).StatusCode);
        var medico = await api.ComoAsync(c.Clinica.Medico.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.GetAsync("/api/conversas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.GetAsync($"/api/midias/{c.Foto}")).StatusCode);

        foreach (var email in new[] { c.Clinica.Recepcionista.Email, c.Clinica.Dono.Email })
        {
            var cliente = await api.ComoAsync(email);
            var lista = await cliente.GetFromJsonAsync<JsonElement>("/api/conversas");
            Assert.Equal(2, lista.GetProperty("itens").GetArrayLength());
        }

        var recepcao = await api.ComoAsync(c.Clinica.Recepcionista.Email);
        var aberta = await recepcao.GetFromJsonAsync<JsonElement>($"/api/conversas/{c.ConversaQr}");
        var foto = Assert.Single(aberta.GetProperty("mensagens").EnumerateArray());
        Assert.Equal("baixada", foto.GetProperty("midia").GetProperty("estado").GetString());
        Assert.True(foto.GetProperty("midia").GetProperty("podeBaixar").GetBoolean());
        Assert.True(aberta.GetProperty("envio").GetProperty("textoLivre").GetBoolean());
    }

    [Fact]
    public async Task OFICIAL_FORA_DO_PLANO_E_409_COM_O_MOTIVO_E_NADA_GRAVADO()
    {
        var c = await CenarioAsync("HttpConvForaPlano");
        var recepcao = await api.ComoAsync(c.Clinica.Recepcionista.Email);

        var resp = await recepcao.PostAsJsonAsync($"/api/conversas/{c.ConversaOficial}/mensagens", new { texto = "Oi" });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var corpo = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(OficialForaDoPlano.Motivo, corpo.GetProperty("erro").GetString());

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        Assert.False(await db.Mensagens.AnyAsync(m => m.ConversaId == c.ConversaOficial));
    }

    [Fact]
    public async Task CONVERSA_E_MIDIA_DE_OUTRA_CLINICA_SAO_404()
    {
        var a = await CenarioAsync("HttpConvIsoA");
        var b = await CenarioAsync("HttpConvIsoB");
        var recepcaoB = await api.ComoAsync(b.Clinica.Recepcionista.Email);

        Assert.Equal(HttpStatusCode.NotFound, (await recepcaoB.GetAsync($"/api/conversas/{a.ConversaQr}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await recepcaoB.PostAsJsonAsync($"/api/conversas/{a.ConversaQr}/mensagens", new { texto = "oi" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await recepcaoB.PutAsJsonAsync($"/api/conversas/{a.ConversaQr}/opt-out", new { ativo = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await recepcaoB.GetAsync($"/api/midias/{a.Foto}")).StatusCode);
    }

    [Fact]
    public async Task O_DOWNLOAD_E_ANEXO_SEM_CACHE_E_SEM_ADIVINHAR_O_TIPO()
    {
        var c = await CenarioAsync("HttpConvMidia");
        var recepcao = await api.ComoAsync(c.Clinica.Recepcionista.Email);

        var resp = await recepcao.GetAsync($"/api/midias/{c.Foto}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("image/jpeg", resp.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", resp.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal($"anexo-{c.Foto}.jpg", resp.Content.Headers.ContentDisposition.FileNameStar ?? resp.Content.Headers.ContentDisposition.FileName);
        Assert.True(resp.Headers.CacheControl!.NoStore);
        Assert.Equal("nosniff", resp.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(MidiaDeTeste.Jpeg, await resp.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task TEMPLATES_SAO_DO_DONO_E_SO_COM_O_OFICIAL_LIBERADO()
    {
        var c = await CenarioAsync("HttpConvTpl");
        var recepcao = await api.ComoAsync(c.Clinica.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/modelos")).StatusCode);

        var dono = await api.ComoAsync(c.Clinica.Dono.Email);
        var semChave = await dono.GetAsync("/api/modelos");
        Assert.Equal(HttpStatusCode.Forbidden, semChave.StatusCode);
        Assert.Equal(OficialForaDoPlano.Motivo,
            (await semChave.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("erro").GetString());

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.Clinicas.IgnoreQueryFilters().Where(x => x.Id == c.Clinica.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.WhatsappOficialLiberado, true));

        var criado = await dono.PostAsJsonAsync("/api/modelos",
            new { nome = "Confirmação de retorno", corpo = "Olá {{nome}}, a {{clinica}} confirma o seu retorno. Até breve!" });
        Assert.Equal(HttpStatusCode.Created, criado.StatusCode);

        var lista = await dono.GetFromJsonAsync<JsonElement>("/api/modelos");
        var conta = Assert.Single(lista.GetProperty("contas").EnumerateArray());
        var modelo = Assert.Single(conta.GetProperty("modelos").EnumerateArray());
        Assert.Equal("confirmacao_de_retorno", modelo.GetProperty("nome").GetString());
        Assert.Equal("utility", modelo.GetProperty("categoria").GetString());
        Assert.Equal("rascunho", modelo.GetProperty("status").GetString());
        Assert.True(modelo.GetProperty("podeSubmeter").GetBoolean());
        // A tela lê o nome legível e a prévia como o paciente recebe, sem {{variável}} crua.
        Assert.Equal("Confirmacao de retorno", modelo.GetProperty("titulo").GetString());
        Assert.StartsWith("Olá Maria, a ", modelo.GetProperty("previa").GetString());
        Assert.DoesNotContain("{{", modelo.GetProperty("previa").GetString());
        Assert.Equal("Maria", lista.GetProperty("exemplos").GetProperty("nome").GetString());

        var invalido = await dono.PostAsJsonAsync("/api/modelos", new { nome = "x", corpo = "Olá {{cpf}}, tudo bem?" });
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);

        // Testar para o próprio número: só aprovado, e o número precisa de DDD. A recepção não testa.
        var id = modelo.GetProperty("id").GetInt64();
        var rascunho = await dono.PostAsJsonAsync($"/api/modelos/{id}/testar", new { telefone = "(84) 98888-7777" });
        Assert.Equal(HttpStatusCode.Conflict, rascunho.StatusCode);
        Assert.Contains("aprovado", (await rascunho.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("erro").GetString());
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.ModelosMensagem.IgnoreQueryFilters().Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, CareIn.Core.Entidades.StatusModelo.Aprovado));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await dono.PostAsJsonAsync($"/api/modelos/{id}/testar", new { telefone = "9888" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await recepcao.PostAsJsonAsync($"/api/modelos/{id}/testar", new { telefone = "(84) 98888-7777" })).StatusCode);
    }

    [Fact]
    public async Task ANEXO_PELA_API_RECUSA_COM_A_FRASE_E_RESPEITA_PAPEL_E_CLINICA()
    {
        var a = await CenarioAsync("HttpConvAnexoA");
        var b = await CenarioAsync("HttpConvAnexoB");
        static MultipartFormDataContent Form(byte[] bytes, string nome)
        {
            var f = new MultipartFormDataContent();
            f.Add(new ByteArrayContent(bytes), "arquivo", nome);
            return f;
        }

        var recepcao = await api.ComoAsync(a.Clinica.Recepcionista.Email);
        var sem = await recepcao.PostAsync($"/api/conversas/{a.ConversaQr}/anexos", new MultipartFormDataContent());
        Assert.Equal(HttpStatusCode.BadRequest, sem.StatusCode);
        Assert.False(string.IsNullOrEmpty((await sem.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("erro").GetString()));

        var exe = await recepcao.PostAsync($"/api/conversas/{a.ConversaQr}/anexos", Form("MZ fake"u8.ToArray(), "exame.pdf"));
        Assert.Equal(HttpStatusCode.BadRequest, exe.StatusCode);
        Assert.Equal(ValidadorMidia.TipoNaoEnviavel, (await exe.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("erro").GetString());

        var medico = await api.ComoAsync(a.Clinica.Medico.Email);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await medico.PostAsync($"/api/conversas/{a.ConversaQr}/anexos", Form(MidiaDeTeste.Jpeg, "f.jpg"))).StatusCode);
        var recepcaoB = await api.ComoAsync(b.Clinica.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.NotFound,
            (await recepcaoB.PostAsync($"/api/conversas/{a.ConversaQr}/anexos", Form(MidiaDeTeste.Jpeg, "f.jpg"))).StatusCode);

        // O que a tela precisa para avisar antes: pode, limite e tipos aceitos.
        var aberta = await recepcao.GetFromJsonAsync<JsonElement>($"/api/conversas/{a.ConversaQr}");
        var anexo = aberta.GetProperty("envio").GetProperty("anexo");
        Assert.True(anexo.GetProperty("pode").GetBoolean());
        Assert.Equal(ValidadorMidia.TamanhoMaximoBytes, anexo.GetProperty("limiteBytes").GetInt64());
        Assert.Contains("application/pdf", anexo.GetProperty("aceitos").EnumerateArray().Select(x => x.GetString()));

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Clinica.Id });
        Assert.Equal(1, await db.Mensagens.CountAsync(m => m.ConversaId == a.ConversaQr));   // só a foto do cenário
    }
}
