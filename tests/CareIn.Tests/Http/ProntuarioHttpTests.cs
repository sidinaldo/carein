using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 4, BLOCO 3: PRONTUÁRIO SIMPLES =====================
///
/// Recepção não lê nem por id direto; só profissional ativo lê, e a leitura vai à trilha. Evolução
/// assinada não muda (nem no banco); adendo preserva o original. Conteúdo cifrado e amarrado ao
/// registro. Documento com download autenticado. Nada apaga em cascata.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class ProntuarioHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Resposta(string Chave, string Rotulo, string Tipo, string? Valor);
    private sealed record Registro(long Id, string Tipo, string Estado, string? Texto, string? Modelo, List<Resposta>? Respostas,
        bool IntegridadeOk, bool PodeEditar, bool PodeAssinar, bool PodeAdendar, List<Registro> Adendos, string Autor);
    private sealed record Documento(long Id, string Tipo, string Descricao, string TipoConteudo, long Tamanho);
    private sealed record Modelo(long Id, string Nome, List<Campo> Campos);
    private sealed record Campo(string Chave, string Rotulo, string Tipo);
    private sealed record Prontuario(long PacienteId, string Paciente, List<Registro> Registros, List<Documento> Documentos);
    private sealed record Recusa(string Erro);

    private sealed record Cenario(Semente.ClinicaSemeada C, long PacienteId, long ProfissionalId, Usuario Medico2);

    /// <summary>Clínica com o médico ligado a um profissional, um segundo médico também profissional e um paciente.</summary>
    private static async Task<Cenario> CenarioAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var agora = DateTime.UtcNow;
        var medico2 = new Usuario
        {
            ClinicaId = c.Id, Nome = $"{marca} Medico2", Email = $"medico2.{Guid.NewGuid():N}@teste.local",
            SenhaHash = HashSenha.Gerar(Semente.SenhaPadrao), Papel = PapelUsuario.Medico, CriadoEm = agora
        };
        db.Usuarios.Add(medico2);
        await db.SaveChangesAsync();
        var prof = new Profissional { ClinicaId = c.Id, Nome = "Dra. Ana", Cor = "#336699", UsuarioId = c.Medico.Id, CriadoEm = agora, AtualizadoEm = agora };
        var prof2 = new Profissional { ClinicaId = c.Id, Nome = "Dr. Beto", Cor = "#996633", UsuarioId = medico2.Id, CriadoEm = agora, AtualizadoEm = agora };
        var pac = new Paciente { ClinicaId = c.Id, Nome = "Joana Prontuário", CriadoEm = agora, AtualizadoEm = agora };
        db.AddRange(prof, prof2, pac);
        await db.SaveChangesAsync();
        return new Cenario(c, pac.Id, prof.Id, medico2);
    }

    private static string Rota(Cenario s) => $"/api/pacientes/{s.PacienteId}/prontuario";

    [Fact]
    public async Task RECEPCAO_NAO_LE_NEM_POR_ID_DIRETO_E_SO_PROFISSIONAL_ATIVO_LE_COM_TRILHA()
    {
        var s = await CenarioAsync("PrLer");
        var recepcao = await api.ComoAsync(s.C.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync(Rota(s))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync($"{Rota(s)}/exportacao")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync($"{Rota(s)}/documentos/1/arquivo")).StatusCode);

        // Dono que não é profissional: o gesto existe, mas o vínculo falta.
        var dono = await api.ComoAsync(s.C.Dono.Email);
        var r = await dono.GetAsync(Rota(s));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("profissional", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        var medico = await api.ComoAsync(s.C.Medico.Email);
        var ok = await medico.GetAsync(Rota(s));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("no-store", ok.Headers.CacheControl?.ToString());

        // Paciente de outra clínica = 404.
        var outra = await CenarioAsync("PrLerOutra");
        Assert.Equal(HttpStatusCode.NotFound, (await medico.GetAsync(Rota(outra))).StatusCode);

        // Profissional desativado perde a leitura.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.True(await db.EventosAcesso.IgnoreQueryFilters().AnyAsync(e =>
            e.ClinicaId == s.C.Id && e.UsuarioId == s.C.Medico.Id && e.Acao == AcoesTrilha.ProntuarioLido && e.Alvo == $"paciente:{s.PacienteId}"));
        await db.Profissionais.IgnoreQueryFilters().Where(p => p.Id == s.ProfissionalId).ExecuteUpdateAsync(u => u.SetProperty(p => p.Ativo, false));
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.GetAsync(Rota(s))).StatusCode);
    }

    [Fact]
    public async Task EVOLUCAO_ASSINADA_NAO_ALTERA_NEM_NO_BANCO_E_ADENDO_PRESERVA_O_ORIGINAL()
    {
        var s = await CenarioAsync("PrEvo");
        var medico = await api.ComoAsync(s.C.Medico.Email);
        var medico2 = await api.ComoAsync(s.Medico2.Email);
        const string Texto = "Paciente refere cefaleia há 3 dias. Conduta: hidratação.";

        var criado = await medico.PostAsJsonAsync($"{Rota(s)}/registros", new { tipo = "evolucao", texto = Texto });
        Assert.Equal(HttpStatusCode.Created, criado.StatusCode);
        var rascunho = (await criado.Content.ReadFromJsonAsync<Registro>())!;
        Assert.Equal("rascunho", rascunho.Estado);
        Assert.True(rascunho.PodeEditar);

        // O rascunho é só do autor: o colega não vê nem mexe.
        Assert.DoesNotContain((await medico2.GetFromJsonAsync<Prontuario>(Rota(s)))!.Registros, x => x.Id == rascunho.Id);
        Assert.Equal(HttpStatusCode.NotFound,
            (await medico2.PostAsync($"{Rota(s)}/registros/{rascunho.Id}/assinar", null)).StatusCode);

        // Em repouso, o texto não aparece.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var bruto = await db.RegistrosClinicos.IgnoreQueryFilters().Where(x => x.Id == rascunho.Id).Select(x => x.Conteudo).FirstAsync();
            Assert.DoesNotContain("cefaleia", bruto);
            Assert.StartsWith("p1.", bruto);
        }

        var editado = (await (await medico.PutAsJsonAsync($"{Rota(s)}/registros/{rascunho.Id}", new { texto = Texto + " Retorno em 7 dias." }))
            .Content.ReadFromJsonAsync<Registro>())!;
        Assert.EndsWith("Retorno em 7 dias.", editado.Texto);

        var assinado = (await (await medico.PostAsync($"{Rota(s)}/registros/{rascunho.Id}/assinar", null)).Content.ReadFromJsonAsync<Registro>())!;
        Assert.Equal("assinado", assinado.Estado);
        Assert.True(assinado.IntegridadeOk);
        Assert.False(assinado.PodeEditar);

        // Assinado: nem a API, nem o banco direto.
        Assert.Equal(HttpStatusCode.Conflict,
            (await medico.PutAsJsonAsync($"{Rota(s)}/registros/{rascunho.Id}", new { texto = "mudado" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await medico.DeleteAsync($"{Rota(s)}/registros/{rascunho.Id}")).StatusCode);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            await Assert.ThrowsAsync<PostgresException>(() => db.RegistrosClinicos.IgnoreQueryFilters()
                .Where(x => x.Id == rascunho.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.HashAssinatura, "0")));
            await Assert.ThrowsAsync<PostgresException>(() => db.RegistrosClinicos.IgnoreQueryFilters()
                .Where(x => x.Id == rascunho.Id).ExecuteDeleteAsync());
        }

        // Adendo do colega: nasce assinado, fica sob o original, e o original continua igual.
        var adendo = await medico2.PostAsJsonAsync($"{Rota(s)}/registros/{rascunho.Id}/adendos", new { texto = "Exame de imagem sem alterações." });
        Assert.Equal(HttpStatusCode.Created, adendo.StatusCode);
        Assert.Equal("assinado", (await adendo.Content.ReadFromJsonAsync<Registro>())!.Estado);
        var lido = (await medico.GetFromJsonAsync<Prontuario>(Rota(s)))!;
        var original = Assert.Single(lido.Registros, x => x.Id == rascunho.Id);
        Assert.Equal(editado.Texto, original.Texto);
        Assert.True(original.IntegridadeOk);
        var a = Assert.Single(original.Adendos);
        Assert.Equal("Exame de imagem sem alterações.", a.Texto);
        Assert.Equal(s.C.Medico.Nome, original.Autor);

        // Adendo em rascunho não existe.
        var outro = (await (await medico.PostAsJsonAsync($"{Rota(s)}/registros", new { tipo = "evolucao", texto = "rascunho" })).Content.ReadFromJsonAsync<Registro>())!;
        Assert.Equal(HttpStatusCode.Conflict,
            (await medico.PostAsJsonAsync($"{Rota(s)}/registros/{outro.Id}/adendos", new { texto = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await medico.DeleteAsync($"{Rota(s)}/registros/{outro.Id}")).StatusCode);
    }

    [Fact]
    public async Task TEXTO_COPIADO_PARA_OUTRO_REGISTRO_NAO_ABRE()
    {
        var s = await CenarioAsync("PrCopia");
        var medico = await api.ComoAsync(s.C.Medico.Email);
        var a = (await (await medico.PostAsJsonAsync($"{Rota(s)}/registros", new { tipo = "evolucao", texto = "segredo do A" })).Content.ReadFromJsonAsync<Registro>())!;
        var b = (await (await medico.PostAsJsonAsync($"{Rota(s)}/registros", new { tipo = "evolucao", texto = "texto do B" })).Content.ReadFromJsonAsync<Registro>())!;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var conteudoA = await db.RegistrosClinicos.IgnoreQueryFilters().Where(x => x.Id == a.Id).Select(x => x.Conteudo).FirstAsync();
            await db.RegistrosClinicos.IgnoreQueryFilters().Where(x => x.Id == b.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Conteudo, conteudoA));
        }
        // A cifra amarra o id do registro: o conteúdo do A no B não abre. O B aparece sem texto e com o
        // alerta de integridade — nunca com o texto do A —, e o resto do prontuário continua legível.
        var r = await medico.GetAsync(Rota(s));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var lido = (await r.Content.ReadFromJsonAsync<Prontuario>())!;
        var registroB = Assert.Single(lido.Registros, x => x.Id == b.Id);
        Assert.False(registroB.IntegridadeOk);
        Assert.Null(registroB.Texto);
        Assert.False(registroB.PodeEditar);
        Assert.Equal("segredo do A", Assert.Single(lido.Registros, x => x.Id == a.Id).Texto);
    }

    [Fact]
    public async Task ANAMNESE_GUARDA_A_COPIA_DOS_CAMPOS_E_RECEPCAO_NAO_EDITA_MODELO()
    {
        var s = await CenarioAsync("PrAnam");
        var medico = await api.ComoAsync(s.C.Medico.Email);
        var recepcao = await api.ComoAsync(s.C.Recepcionista.Email);
        var campos = new[] { new { chave = "queixa", rotulo = "Queixa principal", tipo = "texto_longo" }, new { chave = "alergia", rotulo = "Tem alergia?", tipo = "sim_nao" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PostAsJsonAsync("/api/modelos-anamnese", new { nome = "Geral", campos })).StatusCode);
        var modelo = (await (await medico.PostAsJsonAsync("/api/modelos-anamnese", new { nome = "Geral", campos })).Content.ReadFromJsonAsync<Modelo>())!;

        var r = await medico.PostAsJsonAsync($"{Rota(s)}/registros", new
        {
            tipo = "anamnese", modeloId = modelo.Id, respostas = new Dictionary<string, string> { ["queixa"] = "Dor lombar", ["alergia"] = "sim" }
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var anamnese = (await r.Content.ReadFromJsonAsync<Registro>())!;
        Assert.Equal("Geral", anamnese.Modelo);
        Assert.Equal("Dor lombar", anamnese.Respostas!.Single(x => x.Chave == "queixa").Valor);
        Assert.Equal(HttpStatusCode.BadRequest, (await medico.PostAsJsonAsync($"{Rota(s)}/registros", new
        {
            tipo = "anamnese", modeloId = modelo.Id, respostas = new Dictionary<string, string> { ["alergia"] = "talvez" }
        })).StatusCode);

        // O modelo muda; a anamnese escrita guarda o rótulo de quando foi escrita.
        (await medico.PutAsJsonAsync($"/api/modelos-anamnese/{modelo.Id}",
            new { nome = "Geral v2", campos = new[] { new { chave = "queixa", rotulo = "Motivo da consulta", tipo = "texto" } } })).EnsureSuccessStatusCode();
        await medico.PostAsync($"{Rota(s)}/registros/{anamnese.Id}/assinar", null);
        var lida = (await medico.GetFromJsonAsync<Prontuario>(Rota(s)))!.Registros.Single(x => x.Id == anamnese.Id);
        Assert.Equal("Queixa principal", lida.Respostas!.Single(x => x.Chave == "queixa").Rotulo);
        Assert.Equal("Geral", lida.Modelo);
        Assert.True(lida.IntegridadeOk);
    }

    private static MultipartFormDataContent Arquivo(byte[] bytes, string tipo, string descricao, string mime = "application/pdf")
    {
        var f = new MultipartFormDataContent();
        var a = new ByteArrayContent(bytes);
        a.Headers.ContentType = new MediaTypeHeaderValue(mime);
        f.Add(a, "arquivo", "exame.pdf");
        f.Add(new StringContent(tipo), "tipo");
        f.Add(new StringContent(descricao), "descricao");
        return f;
    }

    [Fact]
    public async Task DOCUMENTO_CIFRADO_NO_DISCO_COM_DOWNLOAD_AUTENTICADO_E_EXPORTACAO_ZIP()
    {
        var s = await CenarioAsync("PrDoc");
        var medico = await api.ComoAsync(s.C.Medico.Email);
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n% exame de sangue da Joana\n%%EOF");

        Assert.Equal(HttpStatusCode.BadRequest,
            (await medico.PostAsync($"{Rota(s)}/documentos", Arquivo(Encoding.UTF8.GetBytes("só texto"), "exame", "Hemograma", "application/pdf"))).StatusCode);
        var enviado = await medico.PostAsync($"{Rota(s)}/documentos", Arquivo(pdf, "exame", "Hemograma"));
        Assert.Equal(HttpStatusCode.Created, enviado.StatusCode);
        var doc = (await enviado.Content.ReadFromJsonAsync<Documento>())!;
        Assert.Equal("application/pdf", doc.TipoConteudo);

        // No disco: cifrado, sem o conteúdo e sem extensão.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var chave = await db.DocumentosClinicos.IgnoreQueryFilters().Where(d => d.Id == doc.Id).Select(d => d.ArquivoChave).FirstAsync();
            var noDisco = await File.ReadAllBytesAsync(Path.Combine(ApiDeTeste.PastaProntuario, chave));
            Assert.DoesNotContain("exame de sangue", Encoding.ASCII.GetString(noDisco));
            await Assert.ThrowsAsync<PostgresException>(() => db.DocumentosClinicos.IgnoreQueryFilters().Where(d => d.Id == doc.Id).ExecuteDeleteAsync());
        }

        var baixado = await medico.GetAsync($"{Rota(s)}/documentos/{doc.Id}/arquivo");
        Assert.Equal(HttpStatusCode.OK, baixado.StatusCode);
        Assert.Equal("no-store", baixado.Headers.CacheControl?.ToString());
        Assert.Equal(pdf, await baixado.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync($"{Rota(s)}/documentos/{doc.Id}/arquivo")).StatusCode);

        var ev = (await (await medico.PostAsJsonAsync($"{Rota(s)}/registros", new { tipo = "evolucao", texto = "Evolução exportada." })).Content.ReadFromJsonAsync<Registro>())!;
        await medico.PostAsync($"{Rota(s)}/registros/{ev.Id}/assinar", null);
        var exp = await medico.GetAsync($"{Rota(s)}/exportacao");
        Assert.Equal("application/zip", exp.Content.Headers.ContentType?.MediaType);
        using var zip = new ZipArchive(new MemoryStream(await exp.Content.ReadAsByteArrayAsync()));
        using (var json = new StreamReader(zip.GetEntry("prontuario.json")!.Open()))
            Assert.Contains("Evolução exportada.", await json.ReadToEndAsync());
        var entrada = Assert.Single(zip.Entries, e => e.FullName.StartsWith("documentos/"));
        using var m = new MemoryStream();
        await entrada.Open().CopyToAsync(m);
        Assert.Equal(pdf, m.ToArray());

        await using var db2 = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.True(await db2.EventosAcesso.IgnoreQueryFilters().AnyAsync(e => e.ClinicaId == s.C.Id && e.Acao == AcoesTrilha.ProntuarioDocumentoBaixado));
        Assert.True(await db2.EventosAcesso.IgnoreQueryFilters().AnyAsync(e => e.ClinicaId == s.C.Id && e.Acao == AcoesTrilha.ProntuarioExportado));
    }

    [Fact]
    public async Task EXCLUIR_CLINICA_OU_PACIENTE_NUNCA_APAGA_PRONTUARIO()
    {
        var s = await CenarioAsync("PrRet");
        var medico = await api.ComoAsync(s.C.Medico.Email);
        var ev = (await (await medico.PostAsJsonAsync($"{Rota(s)}/registros", new { tipo = "evolucao", texto = "Fica 20 anos." })).Content.ReadFromJsonAsync<Registro>())!;
        await medico.PostAsync($"{Rota(s)}/registros/{ev.Id}/assinar", null);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await Assert.ThrowsAsync<PostgresException>(() => db.Pacientes.IgnoreQueryFilters().Where(p => p.Id == s.PacienteId).ExecuteDeleteAsync());
        await Assert.ThrowsAsync<PostgresException>(() => db.Clinicas.IgnoreQueryFilters().Where(c => c.Id == s.C.Id).ExecuteDeleteAsync());
        Assert.True(await db.RegistrosClinicos.IgnoreQueryFilters().AnyAsync(r => r.Id == ev.Id));
    }
}

public sealed class CifraProntuarioTests
{
    private static OpcoesProntuario Op(string mestra, string? anterior = null) => new() { ChaveMestra = mestra, ChaveMestraAnterior = anterior };

    [Fact]
    public void TROCA_DA_MESTRA_ABRE_PELA_ANTERIOR_E_PEDE_REEMBRULHO()
    {
        var velha = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var nova = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var chave = CifraProntuario.NovaChaveDeClinica();
        var embrulhada = new CifraProntuario(Op(velha)).Embrulhar(chave, 7, 1);

        var (aberta, reembrulhar) = new CifraProntuario(Op(nova, velha)).Desembrulhar(embrulhada, 7, 1);
        Assert.Equal(chave, aberta);
        Assert.True(reembrulhar);
        // Sem a anterior, não abre; noutra clínica ou versão, também não.
        Assert.ThrowsAny<CryptographicException>(() => new CifraProntuario(Op(nova)).Desembrulhar(embrulhada, 7, 1));
        Assert.ThrowsAny<CryptographicException>(() => new CifraProntuario(Op(velha)).Desembrulhar(embrulhada, 8, 1));
    }

    [Fact]
    public void CONTEUDO_SO_ABRE_NO_MESMO_PACIENTE_E_REGISTRO()
    {
        var chave = CifraProntuario.NovaChaveDeClinica();
        var c = CifraProntuario.CifrarTexto(chave, 1, "texto clínico", CifraProntuario.AadRegistro(1, 2, 3));
        Assert.Equal("texto clínico", CifraProntuario.DecifrarTexto(chave, c, CifraProntuario.AadRegistro(1, 2, 3)));
        Assert.ThrowsAny<CryptographicException>(() => CifraProntuario.DecifrarTexto(chave, c, CifraProntuario.AadRegistro(1, 9, 3)));
        Assert.ThrowsAny<CryptographicException>(() => CifraProntuario.DecifrarTexto(chave, c, CifraProntuario.AadRegistro(1, 2, 4)));
    }

    [Fact]
    public void SEM_CHAVE_MESTRA_A_API_NAO_SOBE() =>
        Assert.Throws<InvalidOperationException>(() => new CifraProntuario(Op("")));
}
