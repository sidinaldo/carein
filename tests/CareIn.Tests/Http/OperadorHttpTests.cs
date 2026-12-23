using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 4, BLOCO 6: PAINEL DO OPERADOR =====================
///
/// O operador SoftIO enxerga as clínicas como cliente (equipe, WhatsApp, números do piloto) e nunca
/// dado de paciente; bloqueia e desbloqueia com motivo e trilha; reenvia convite só para quem não
/// aceitou, e nunca troca senha.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class OperadorHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Whats(int Numeros, int Conectados, int Limite, bool OficialLiberado, int AlertasCriticos);
    private sealed record Linha(long Id, string Nome, string Slug, bool Bloqueada, string? BloqueadaEm, string? MotivoBloqueio,
        string CriadaEm, int Usuarios, int ConvitesPendentes, string? UltimoAcessoEm, Whats Whatsapp);
    private sealed record Usu(long Id, string Nome, string Email, string Papel, bool Ativo, bool ConvitePendente);
    private sealed record Metr(int Consultas);
    private sealed record Ev(string Quando, string Acao, string? Alvo);
    private sealed record Detalhe(Linha Clinica, List<Usu> Usuarios, Metr Metricas, List<Ev> UltimosEventosDoOperador);
    private sealed record Convite(long UsuarioId, string Token, string ExpiraEm);
    private sealed record Criada(long ClinicaId, string Slug, long DonoId, string? ConviteToken);

    private HttpRequestMessage Pedido(HttpMethod metodo, string rota, object? corpo = null, string? chave = ApiDeTeste.ChaveAdmin)
    {
        var p = new HttpRequestMessage(metodo, rota);
        if (corpo is not null) p.Content = JsonContent.Create(corpo);
        if (chave is not null) p.Headers.Add("X-Chave-Admin", chave);
        return p;
    }

    private Task<HttpResponseMessage> EnviarAsync(HttpMethod metodo, string rota, object? corpo = null, string? chave = ApiDeTeste.ChaveAdmin) =>
        api.CreateClient().SendAsync(Pedido(metodo, rota, corpo, chave));

    [Fact]
    public async Task OPERADOR_VE_A_CLINICA_COMO_CLIENTE_E_NUNCA_O_PACIENTE()
    {
        var c = await Semente.ClinicaAsync("OpVer");
        var dono = await api.ComoAsync(c.Dono.Email);
        const string NomePaciente = "Genoveva Pacientíssima";
        (await dono.PostAsJsonAsync("/api/pacientes",
            new { nome = NomePaciente, telefone = "84999112233", email = (string?)null, dataNascimento = (string?)null, cpf = (string?)null })).EnsureSuccessStatusCode();

        // Sem chave ou com chave errada: 401, sem eco.
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnviarAsync(HttpMethod.Get, "/api/admin/operador/clinicas", chave: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnviarAsync(HttpMethod.Get, "/api/admin/operador/clinicas", chave: "errada")).StatusCode);
        // O token de quem é da clínica não abre a área do operador.
        Assert.Equal(HttpStatusCode.Unauthorized, (await dono.GetAsync("/api/admin/operador/clinicas")).StatusCode);

        var lista = (await (await EnviarAsync(HttpMethod.Get, "/api/admin/operador/clinicas")).Content.ReadFromJsonAsync<List<Linha>>())!;
        var linha = Assert.Single(lista, l => l.Id == c.Id);
        Assert.False(linha.Bloqueada);
        Assert.Equal(3, linha.Usuarios);
        Assert.NotNull(linha.UltimoAcessoEm);
        Assert.Equal(Clinica.LimiteConexoesPadrao, linha.Whatsapp.Limite);

        var resp = await EnviarAsync(HttpMethod.Get, $"/api/admin/operador/clinicas/{c.Id}");
        var bruto = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(NomePaciente, bruto);
        Assert.DoesNotContain("999112233", bruto);
        var detalhe = (await resp.Content.ReadFromJsonAsync<Detalhe>())!;
        Assert.Equal(3, detalhe.Usuarios.Count);
        Assert.Equal(0, detalhe.Metricas.Consultas);
        Assert.Contains(detalhe.UltimosEventosDoOperador, e => e.Acao == AcoesTrilha.ClinicaCriada);

        Assert.Equal(HttpStatusCode.NotFound, (await EnviarAsync(HttpMethod.Get, "/api/admin/operador/clinicas/999999999")).StatusCode);
    }

    private sealed record WhatsDireito(int Limite, int LimiteDoPlano, bool LimiteProprio, bool OficialLiberado, bool OficialDoPlano, bool OficialAParte);
    private sealed record LinhaDireito(WhatsDireito Whatsapp);
    private sealed record DetalheDireito(LinhaDireito Clinica);

    [Fact]
    public async Task O_DETALHE_DIZ_SE_O_DIREITO_VEM_DO_PLANO_OU_DE_AJUSTE_PROPRIO()
    {
        var c = await Semente.ClinicaAsync("OpDireito");
        async Task<WhatsDireito> Ver() => (await (await EnviarAsync(HttpMethod.Get, $"/api/admin/operador/clinicas/{c.Id}"))
            .Content.ReadFromJsonAsync<DetalheDireito>())!.Clinica.Whatsapp;
        Assert.Equal(new WhatsDireito(5, 5, false, false, false, false), await Ver());

        // Motivo longo cabe inteiro na trilha.
        var motivo = new string('m', 300);
        (await EnviarAsync(HttpMethod.Put, $"/api/admin/clinicas/{c.Id}/limite-conexoes", new { limite = 9, motivo })).EnsureSuccessStatusCode();
        (await EnviarAsync(HttpMethod.Put, $"/api/admin/clinicas/{c.Id}/whatsapp-oficial", new { liberado = true })).EnsureSuccessStatusCode();
        Assert.Equal(new WhatsDireito(9, 5, true, true, false, true), await Ver());

        // No plano Clínica o oficial vem do plano, mesmo sem ajuste próprio.
        (await EnviarAsync(HttpMethod.Put, $"/api/admin/clinicas/{c.Id}/whatsapp-oficial", new { liberado = false })).EnsureSuccessStatusCode();
        (await EnviarAsync(HttpMethod.Put, $"/api/admin/clinicas/{c.Id}/limite-conexoes", new { voltarAoPlano = true })).EnsureSuccessStatusCode();
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var clinica = await db.Planos.Where(p => p.Codigo == "clinica").Select(p => p.Id).SingleAsync();
            await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.PlanoId, clinica));
            Assert.True(await db.EventosAcesso.IgnoreQueryFilters().AnyAsync(e => e.ClinicaId == c.Id && e.Alvo!.EndsWith(motivo)));
        }
        Assert.Equal(new WhatsDireito(3, 3, false, true, true, false), await Ver());
        // Bloquear com o motivo no tamanho máximo que a tela aceita também funciona.
        Assert.Equal(HttpStatusCode.OK, (await EnviarAsync(HttpMethod.Post, $"/api/admin/operador/clinicas/{c.Id}/bloqueio", new { motivo })).StatusCode);
    }

    [Fact]
    public async Task BLOQUEIO_DERRUBA_SESSOES_E_LOGIN_SEM_APAGAR_NADA_E_O_DESBLOQUEIO_PEDE_LOGIN_NOVO()
    {
        var c = await Semente.ClinicaAsync("OpBloq");
        var dono = await api.ComoAsync(c.Dono.Email);
        Assert.Equal(HttpStatusCode.OK, (await dono.GetAsync("/api/pacientes")).StatusCode);
        var rota = $"/api/admin/operador/clinicas/{c.Id}/bloqueio";

        // Sem motivo, não bloqueia.
        Assert.Equal(HttpStatusCode.BadRequest, (await EnviarAsync(HttpMethod.Post, rota, new { motivo = "  " })).StatusCode);

        var bloqueio = await EnviarAsync(HttpMethod.Post, rota, new { motivo = "Teste de bloqueio" });
        Assert.Equal(HttpStatusCode.OK, bloqueio.StatusCode);
        var linha = (await bloqueio.Content.ReadFromJsonAsync<Linha>())!;
        Assert.True(linha.Bloqueada);
        Assert.Equal("Teste de bloqueio", linha.MotivoBloqueio);
        Assert.Equal(HttpStatusCode.Conflict, (await EnviarAsync(HttpMethod.Post, rota, new { motivo = "de novo" })).StatusCode);

        // A sessão aberta cai na hora, e ninguém entra.
        Assert.Equal(HttpStatusCode.Unauthorized, (await dono.GetAsync("/api/pacientes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(c.Dono.Email, Semente.SenhaPadrao)).StatusCode);

        // Nada foi apagado; a trilha tem o motivo.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            Assert.Equal(3, await db.Usuarios.IgnoreQueryFilters().CountAsync(u => u.ClinicaId == c.Id));
            Assert.True(await db.EventosAcesso.IgnoreQueryFilters().AnyAsync(e =>
                e.ClinicaId == c.Id && e.Acao == AcoesTrilha.ClinicaBloqueada && e.Alvo == "motivo:Teste de bloqueio" && e.UsuarioId == null));
        }

        var desbloqueio = await EnviarAsync(HttpMethod.Delete, rota);
        Assert.False((await desbloqueio.Content.ReadFromJsonAsync<Linha>())!.Bloqueada);
        Assert.Equal(HttpStatusCode.Conflict, (await EnviarAsync(HttpMethod.Delete, rota)).StatusCode);

        // O token de antes do bloqueio não volta a valer; o login novo entra.
        Assert.Equal(HttpStatusCode.Unauthorized, (await dono.GetAsync("/api/pacientes")).StatusCode);
        var novo = await api.ComoAsync(c.Dono.Email);
        Assert.Equal(HttpStatusCode.OK, (await novo.GetAsync("/api/pacientes")).StatusCode);

        // Ações do operador sem chave: recusadas, e a clínica de outro id = 404.
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnviarAsync(HttpMethod.Post, rota, new { motivo = "x" }, chave: "errada")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await EnviarAsync(HttpMethod.Post, "/api/admin/operador/clinicas/999999999/bloqueio", new { motivo = "x" })).StatusCode);
    }

    [Fact]
    public async Task CLINICA_NASCE_COM_DONO_POR_CONVITE_E_O_OPERADOR_SO_REENVIA_A_QUEM_NAO_ACEITOU()
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        var email = $"dono.conv.{sufixo}@teste.local";
        var criacao = await EnviarAsync(HttpMethod.Post, "/api/admin/clinicas",
            new { nome = "Clínica Convite", slug = $"conv-{sufixo}", nomeDono = "Dona Convite", emailDono = email });
        Assert.Equal(HttpStatusCode.Created, criacao.StatusCode);
        Assert.Equal("no-store", criacao.Headers.CacheControl?.ToString());
        var criada = (await criacao.Content.ReadFromJsonAsync<Criada>())!;
        Assert.False(string.IsNullOrEmpty(criada.ConviteToken));

        // Sem senha, não entra; o convite abre.
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.LoginAsync(email, "qualquer-senha-1")).StatusCode);
        var anonimo = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await anonimo.PostAsJsonAsync("/api/convite/consultar", new { token = criada.ConviteToken })).StatusCode);

        // O operador gera um link novo: o antigo deixa de valer.
        var rota = $"/api/admin/operador/clinicas/{criada.ClinicaId}/usuarios/{criada.DonoId}/convite";
        var reenvio = await EnviarAsync(HttpMethod.Post, rota);
        Assert.Equal("no-store", reenvio.Headers.CacheControl?.ToString());
        var convite = (await reenvio.Content.ReadFromJsonAsync<Convite>())!;
        Assert.NotEqual(criada.ConviteToken, convite.Token);
        Assert.Equal(HttpStatusCode.NotFound, (await anonimo.PostAsJsonAsync("/api/convite/consultar", new { token = criada.ConviteToken })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await anonimo.PostAsJsonAsync("/api/convite/aceitar", new { token = convite.Token, senha = "senha-da-dona-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.LoginAsync(email, "senha-da-dona-1")).StatusCode);

        // Quem já aceitou: o operador não mexe (não troca senha).
        Assert.Equal(HttpStatusCode.Conflict, (await EnviarAsync(HttpMethod.Post, rota)).StatusCode);

        // Usuário de outra clínica pelo id desta: 404.
        var outra = await Semente.ClinicaAsync("OpConv");
        Assert.Equal(HttpStatusCode.NotFound,
            (await EnviarAsync(HttpMethod.Post, $"/api/admin/operador/clinicas/{criada.ClinicaId}/usuarios/{outra.Dono.Id}/convite")).StatusCode);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        Assert.True(await db.EventosAcesso.IgnoreQueryFilters().AnyAsync(e =>
            e.ClinicaId == criada.ClinicaId && e.Acao == AcoesTrilha.ConviteReenviadoPeloOperador && e.Alvo == $"usuario:{criada.DonoId}"));
    }
}
