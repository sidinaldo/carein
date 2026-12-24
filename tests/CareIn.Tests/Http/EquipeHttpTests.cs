using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>Fase 2, bloco 1: equipe com convite, desativação, exceções de permissão por pessoa e os
/// dados da clínica — pela API de verdade.</summary>
[Collection("banco")]
public sealed class EquipeHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Convite(long UsuarioId, string Token, DateTime ExpiraEm);
    private sealed record Membro(long Id, string Nome, string Email, string Papel, bool Ativo, string Situacao);
    private sealed record MembroNaLista(long Id, string Nome, string? Email, DateTime? UltimoAcessoEm, string Situacao);
    private sealed record Gesto(string Permissao, bool DoPapel, bool Efetiva, bool? Excecao);
    private sealed record PermissoesMembro(long UsuarioId, string Papel, bool Editavel, List<Gesto> Gestos);
    private sealed record Eu(long Id, string Papel, List<string> Permissoes);

    private static string Email(string marca) => $"{marca.ToLowerInvariant()}-{Guid.NewGuid():N}@teste.local";

    // ==================================================================== convite
    [Fact]
    public async Task CONVITE_SEM_SENHA_SO_ENTRA_DEPOIS_DO_ACEITE_E_O_LINK_E_DE_UM_USO()
    {
        var c = await Semente.ClinicaAsync("Convite");
        var dono = await api.ComoAsync(c.Dono.Email);
        var email = Email("convidada");

        var resp = await dono.PostAsJsonAsync("/api/equipe/convites", new { nome = "Rita Recepção", email, papel = "recepcionista" });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var convite = (await resp.Content.ReadFromJsonAsync<Convite>())!;

        // Na equipe, como convite pendente; o banco guarda só o hash.
        var membro = await dono.GetFromJsonAsync<Membro>($"/api/equipe/{convite.UsuarioId}");
        Assert.Equal("convite_pendente", membro!.Situacao);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var u = await db.Usuarios.IgnoreQueryFilters().SingleAsync(x => x.Id == convite.UsuarioId);
            Assert.Null(u.SenhaHash);
            Assert.NotEqual(convite.Token, u.ConviteHash);
        }

        // Antes do aceite, nenhuma senha entra.
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(email, "senha-qualquer-1")).StatusCode);

        var anonimo = api.CreateClient();
        var consulta = await anonimo.PostAsJsonAsync("/api/convite/consultar", new { token = convite.Token });
        Assert.Equal(HttpStatusCode.OK, consulta.StatusCode);
        Assert.Contains("Rita Recepção", await consulta.Content.ReadAsStringAsync());

        var curta = await anonimo.PostAsJsonAsync("/api/convite/aceitar", new { token = convite.Token, senha = "curta" });
        Assert.Equal(HttpStatusCode.BadRequest, curta.StatusCode);

        var aceite = await anonimo.PostAsJsonAsync("/api/convite/aceitar", new { token = convite.Token, senha = "senha-da-rita-1" });
        Assert.Equal(HttpStatusCode.NoContent, aceite.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.LoginAsync(email, "senha-da-rita-1")).StatusCode);

        // O mesmo link de novo: inválido.
        var reuso = await anonimo.PostAsJsonAsync("/api/convite/aceitar", new { token = convite.Token, senha = "outra-senha-123" });
        Assert.Equal(HttpStatusCode.NotFound, reuso.StatusCode);
    }

    [Fact]
    public async Task CONVITE_VENCIDO_NAO_ABRE_E_A_RENOVACAO_TROCA_O_LINK()
    {
        var c = await Semente.ClinicaAsync("ConviteVenc");
        var dono = await api.ComoAsync(c.Dono.Email);
        var convite = (await (await dono.PostAsJsonAsync("/api/equipe/convites",
            new { nome = "Mário Médico", email = Email("medico"), papel = "medico" })).Content.ReadFromJsonAsync<Convite>())!;

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.Usuarios.IgnoreQueryFilters().Where(u => u.Id == convite.UsuarioId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.ConviteExpiraEm, DateTime.UtcNow.AddMinutes(-1)));

        var anonimo = api.CreateClient();
        var vencido = await anonimo.PostAsJsonAsync("/api/convite/aceitar", new { token = convite.Token, senha = "senha-do-mario-1" });
        Assert.Equal(HttpStatusCode.BadRequest, vencido.StatusCode);
        Assert.Contains("venceu", await vencido.Content.ReadAsStringAsync());
        Assert.Equal("convite_expirado", (await dono.GetFromJsonAsync<Membro>($"/api/equipe/{convite.UsuarioId}"))!.Situacao);

        var novo = (await (await dono.PostAsync($"/api/equipe/{convite.UsuarioId}/convite", null)).Content.ReadFromJsonAsync<Convite>())!;
        Assert.NotEqual(convite.Token, novo.Token);
        Assert.Equal(HttpStatusCode.NotFound,
            (await anonimo.PostAsJsonAsync("/api/convite/consultar", new { token = convite.Token })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await anonimo.PostAsJsonAsync("/api/convite/aceitar", new { token = novo.Token, senha = "senha-do-mario-1" })).StatusCode);

        // Aceito: não se renova mais.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync($"/api/equipe/{convite.UsuarioId}/convite", null)).StatusCode);
    }

    [Fact]
    public async Task SO_O_DONO_MEXE_NA_EQUIPE()
    {
        var c = await Semente.ClinicaAsync("SoDonoEquipe");
        foreach (var email in new[] { c.Recepcionista.Email, c.Medico.Email })
        {
            var cliente = await api.ComoAsync(email);
            var corpo = new { nome = "X", email = Email("x"), papel = "dono" };
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.PostAsJsonAsync("/api/equipe/convites", corpo)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await cliente.PutAsJsonAsync($"/api/equipe/{c.Dono.Id}/ativo", new { ativo = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await cliente.PutAsJsonAsync($"/api/equipe/{c.Medico.Id}/permissoes", new { permissao = "agendar", concedida = true })).StatusCode);
        }
    }

    private sealed record PapelExplicado(string Papel, List<string> Pode);

    [Fact]
    public async Task PAPEIS_EXPLICADOS_SAEM_DA_MESMA_TABELA_DAS_ROTAS()
    {
        var c = await Semente.ClinicaAsync("PapeisExplicados");
        var dono = await api.ComoAsync(c.Dono.Email);
        var papeis = (await dono.GetFromJsonAsync<List<PapelExplicado>>("/api/equipe/papeis"))!;
        Assert.Equal(["recepcionista", "medico", "dono"], papeis.Select(p => p.Papel));
        var recepcao = papeis[0].Pode;
        Assert.Contains("agendar", recepcao);
        Assert.DoesNotContain("ler_prontuario", recepcao);
        Assert.Contains("ler_prontuario", papeis[1].Pode);
        Assert.Contains("configurar_clinica", papeis[2].Pode);
    }

    // ==================================================================== desativar
    [Fact]
    public async Task DESATIVAR_DERRUBA_A_SESSAO_E_O_DONO_NAO_SE_TRANCA_PARA_FORA()
    {
        var c = await Semente.ClinicaAsync("Desativa");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.OK, (await recepcao.GetAsync("/api/auth/eu")).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await dono.PutAsJsonAsync($"/api/equipe/{c.Dono.Id}/ativo", new { ativo = false })).StatusCode);

        var resp = await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/ativo", new { ativo = false });
        Assert.Equal("inativo", (await resp.Content.ReadFromJsonAsync<Membro>())!.Situacao);
        Assert.Equal(HttpStatusCode.Unauthorized, (await recepcao.GetAsync("/api/auth/eu")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(c.Recepcionista.Email, Semente.SenhaPadrao)).StatusCode);

        await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/ativo", new { ativo = true });
        Assert.Equal(HttpStatusCode.OK, (await api.LoginAsync(c.Recepcionista.Email, Semente.SenhaPadrao)).StatusCode);
    }

    // ==================================================================== exceções
    [Fact]
    public async Task EXCECAO_POR_PESSOA_VALE_NA_HORA_SEM_NOVO_LOGIN()
    {
        var c = await Semente.ClinicaAsync("Excecao");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/trilha")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recepcao.GetAsync("/api/conversas")).StatusCode);

        var perm = await (await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes",
            new { permissao = "ver_trilha", concedida = true })).Content.ReadFromJsonAsync<PermissoesMembro>();
        Assert.Contains(perm!.Gestos, g => g.Permissao == "ver_trilha" && g.Efetiva && g.Excecao == true && !g.DoPapel);
        await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes", new { permissao = "atender_conversas", concedida = false });

        // O mesmo token, sem novo login.
        Assert.Equal(HttpStatusCode.OK, (await recepcao.GetAsync("/api/trilha")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/conversas")).StatusCode);
        var eu = await recepcao.GetFromJsonAsync<Eu>("/api/auth/eu");
        Assert.Contains("ver_trilha", eu!.Permissoes);
        Assert.DoesNotContain("atender_conversas", eu.Permissoes);

        // Voltar ao papel apaga a linha.
        await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes", new { permissao = "ver_trilha", concedida = (bool?)null });
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/trilha")).StatusCode);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.Equal(["atender_conversas"], await db.PermissoesDeUsuario.IgnoreQueryFilters()
            .Where(p => p.UsuarioId == c.Recepcionista.Id).Select(p => p.Permissao).ToListAsync());
        Assert.True(await db.EventosAcesso.IgnoreQueryFilters()
            .AnyAsync(e => e.ClinicaId == c.Id && e.Acao == AcoesTrilha.PermissaoAlterada));
    }

    [Fact]
    public async Task GESTO_DO_DONO_NAO_SE_ENTREGA_NEM_FORJADO_NO_BANCO()
    {
        var c = await Semente.ClinicaAsync("Indelegavel");
        var dono = await api.ComoAsync(c.Dono.Email);

        foreach (var gesto in new[] { "gerenciar_equipe", "configurar_clinica" })
            Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes",
                new { permissao = gesto, concedida = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync($"/api/equipe/{c.Dono.Id}/permissoes",
            new { permissao = "agendar", concedida = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes",
            new { permissao = "virar_admin", concedida = true })).StatusCode);

        // Linha forjada direto no banco: ignorada no cálculo.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.PermissoesDeUsuario.Add(new UsuarioPermissao
            {
                ClinicaId = c.Id, UsuarioId = c.Recepcionista.Id,
                Permissao = Permissoes.NaApi(Permissao.GerenciarEquipe), Concedida = true, CriadoEm = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PostAsJsonAsync("/api/equipe/convites",
            new { nome = "Intrusa", email = Email("intrusa"), papel = "dono" })).StatusCode);
        Assert.DoesNotContain("gerenciar_equipe", (await recepcao.GetFromJsonAsync<Eu>("/api/auth/eu"))!.Permissoes);
    }

    [Fact]
    public async Task O_BANCO_RECUSA_EXCECAO_QUE_ATRAVESSA_CLINICA_E_CONTA_SEM_ENTRADA()
    {
        var a = await Semente.ClinicaAsync("PermA");
        var b = await Semente.ClinicaAsync("PermB");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        db.PermissoesDeUsuario.Add(new UsuarioPermissao
        {
            ClinicaId = b.Id, UsuarioId = a.Recepcionista.Id, Permissao = "agendar", Concedida = true, CriadoEm = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        db.Usuarios.Add(new Usuario
        {
            ClinicaId = a.Id, Nome = "Sem entrada", Email = Email("sem"), Papel = PapelUsuario.Medico, CriadoEm = DateTime.UtcNow
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ID_DE_OUTRA_CLINICA_E_404_NA_EQUIPE_NOVA()
    {
        var a = await Semente.ClinicaAsync("EqA");
        var b = await Semente.ClinicaAsync("EqB");
        var donoB = await api.ComoAsync(b.Dono.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/equipe/{a.Recepcionista.Id}/permissoes")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PutAsJsonAsync($"/api/equipe/{a.Recepcionista.Id}/permissoes",
            new { permissao = "ver_trilha", concedida = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PutAsJsonAsync($"/api/equipe/{a.Recepcionista.Id}/ativo",
            new { ativo = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PostAsync($"/api/equipe/{a.Recepcionista.Id}/convite", null)).StatusCode);
    }

    // ==================================================================== clínica
    [Fact]
    public async Task DADOS_DA_CLINICA_TODOS_VEEM_SO_O_DONO_ALTERA()
    {
        var c = await Semente.ClinicaAsync("DadosClin");
        var medico = await api.ComoAsync(c.Medico.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        var dono = await api.ComoAsync(c.Dono.Email);

        Assert.Equal(HttpStatusCode.OK, (await medico.GetAsync("/api/clinica")).StatusCode);
        var corpo = new { nome = "Clínica Nova", fusoHorario = "America/Recife", telefone = "84 3333-4444",
            emailContato = "Contato@Clinica.com", endereco = "Rua A, 10" };
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PutAsJsonAsync("/api/clinica", corpo)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await dono.PutAsJsonAsync("/api/clinica", corpo with { fusoHorario = "Lua/Base" })).StatusCode);

        var ok = await dono.PutAsJsonAsync("/api/clinica", corpo);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var texto = await ok.Content.ReadAsStringAsync();
        Assert.Contains("America/Recife", texto);
        Assert.Contains("contato@clinica.com", texto);
        Assert.Contains("(84) 3333-4444", texto); // telefone sai formatado

        var ruim = await dono.PutAsJsonAsync("/api/clinica", corpo with { telefone = "3333-44" });
        Assert.Equal(HttpStatusCode.BadRequest, ruim.StatusCode);
        Assert.Contains("DDD", await ruim.Content.ReadAsStringAsync());
        // Celular sem o 9 na frente e DDD com zero: fora do formato, e a frase diz qual é o certo.
        foreach (var fora in new[] { "(84) 88888-7777", "(04) 3222-4455", "+1 415 555 0100 22" })
        {
            var r = await dono.PutAsJsonAsync("/api/clinica", corpo with { telefone = fora });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("fixo com 8 dígitos", await r.Content.ReadAsStringAsync());
        }
        Assert.Contains("(84) 98888-7777", await (await dono.PutAsJsonAsync("/api/clinica", corpo with { telefone = "+55 84 98888-7777" })).Content.ReadAsStringAsync());
        Assert.Contains("0800 123 4567", await (await dono.PutAsJsonAsync("/api/clinica", corpo with { telefone = "0800-123-4567" })).Content.ReadAsStringAsync());

        var passos = await dono.GetStringAsync("/api/clinica/primeiros-passos");
        Assert.Contains("\"codigo\":\"dados_clinica\",\"titulo\":\"Preencher o telefone de contato da clínica\",\"feito\":true", passos);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/clinica/primeiros-passos")).StatusCode);
    }

    [Fact]
    public async Task A_LISTA_DA_EQUIPE_NAO_ENTREGA_DADOS_DOS_COLEGAS_A_QUEM_NAO_PRECISA()
    {
        var c = await Semente.ClinicaAsync("EquipeLista");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        var medico = await api.ComoAsync(c.Medico.Email);

        foreach (var cliente in new[] { recepcao, medico })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/equipe")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync($"/api/equipe/{c.Dono.Id}")).StatusCode);
        }

        // O dono vê tudo.
        var doDono = (await dono.GetFromJsonAsync<List<MembroNaLista>>("/api/equipe"))!;
        Assert.Contains(doDono, m => m.Id == c.Dono.Id && m.Email == c.Dono.Email && m.UltimoAcessoEm != null);

        // Quem recebeu os cadastros vê os nomes, para ligar o profissional ao login, e só.
        (await dono.PutAsJsonAsync($"/api/equipe/{c.Recepcionista.Id}/permissoes",
            new { permissao = "gerenciar_cadastros", concedida = true })).EnsureSuccessStatusCode();
        var dosCadastros = (await recepcao.GetFromJsonAsync<List<MembroNaLista>>("/api/equipe"))!;
        Assert.Equal(doDono.Select(m => (m.Id, m.Nome, m.Situacao)), dosCadastros.Select(m => (m.Id, m.Nome, m.Situacao)));
        Assert.All(dosCadastros, m => { Assert.Null(m.Email); Assert.Null(m.UltimoAcessoEm); });
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync($"/api/equipe/{c.Dono.Id}")).StatusCode);
    }
}
