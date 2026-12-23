using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 4, BLOCO 4: LGPD MÍNIMA =====================
///
/// Documentos versionados com aceite registrado (sem aceite, só se lê e aceita); histórico de
/// consentimento que não se apaga; pedidos do titular com prazo; exportação; anonimização que respeita
/// a retenção do prontuário.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class LgpdHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Doc(long Id, string Tipo, string Versao, string Titulo, string Conteudo, string PublicadoEm);
    private sealed record Pendencias(List<Doc> Pendentes);
    private sealed record Aceite(string Usuario, string Papel, string Tipo, string Versao, string AceitoEm);
    private sealed record Pac(long Id);
    private sealed record Prof(long Id);
    private sealed record Consulta(long Id);
    private sealed record Consentimento(string Acao, string? Motivo, string? Usuario, string Quando);
    private sealed record Solicitacao(long Id, long? PacienteId, string Nome, string? Contato, string Tipo, string Estado, string? Detalhe,
        string? Resposta, string RecebidaEm, string PrazoEm, bool Vencida, string? ConcluidaEm);
    private sealed record Privacidade(bool NaoQuerMensagem, List<Consentimento> Historico, List<Solicitacao> Solicitacoes,
        bool PodeAnonimizar, string? MotivoNaoAnonimiza);
    private sealed record Recusa(string Erro);
    private sealed record Publicado(long Id, bool Vigente, int Aceites, int Faltam);

    private Task<HttpResponseMessage> PublicarAsync(string tipo, string versao, string? chave = ApiDeTeste.ChaveAdmin)
    {
        var pedido = new HttpRequestMessage(HttpMethod.Post, "/api/admin/documentos-legais")
        {
            Content = JsonContent.Create(new { tipo, versao, titulo = $"Título {tipo}", conteudo = $"Texto de teste {tipo} {versao}." })
        };
        if (chave is not null) pedido.Headers.Add("X-Chave-Admin", chave);
        return api.CreateClient().SendAsync(pedido);
    }

    /// <summary>Documento legal é GLOBAL: o teste limpa o que publicou, para não pôr aceite pendente nos outros.</summary>
    private static async Task LimparDocumentosAsync(string marca)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var ids = await db.DocumentosLegais.Where(d => d.Versao.StartsWith(marca)).Select(d => d.Id).ToListAsync();
        await db.AceitesLegais.IgnoreQueryFilters().Where(a => ids.Contains(a.DocumentoId)).ExecuteDeleteAsync();
        await db.DocumentosLegais.Where(d => ids.Contains(d.Id)).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task SEM_ACEITE_DA_VERSAO_VIGENTE_SO_SE_LE_E_ACEITA()
    {
        var marca = "t" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var c = await Semente.ClinicaAsync("LgpdAceite");
            Assert.Equal(HttpStatusCode.Unauthorized, (await PublicarAsync("termos_uso", marca + "-1", "errada")).StatusCode);
            var termos = (await (await PublicarAsync("termos_uso", marca + "-1")).Content.ReadFromJsonAsync<Doc>())!;
            Assert.Equal(HttpStatusCode.Conflict, (await PublicarAsync("termos_uso", marca + "-1")).StatusCode);
            var privacidade = (await (await PublicarAsync("politica_privacidade", marca + "-1")).Content.ReadFromJsonAsync<Doc>())!;
            var contrato = (await (await PublicarAsync("contrato_operador", marca + "-1")).Content.ReadFromJsonAsync<Doc>())!;

            // Público: quem ainda não tem conta lê termos e privacidade.
            var publico = (await api.CreateClient().GetFromJsonAsync<Doc>("/api/legal/politica_privacidade"))!;
            Assert.Equal(privacidade.Id, publico.Id);

            // A recepcionista aceita termos e privacidade; o dono, também o contrato.
            var recepcao = await api.ComoAsync(c.Recepcionista.Email);
            var pend = (await recepcao.GetFromJsonAsync<Pendencias>("/api/legal/pendencias"))!;
            Assert.Equal(new[] { termos.Id, privacidade.Id }.Order(), pend.Pendentes.Select(d => d.Id).Order());
            var dono = await api.ComoAsync(c.Dono.Email);
            Assert.Equal(3, (await dono.GetFromJsonAsync<Pendencias>("/api/legal/pendencias"))!.Pendentes.Count);

            // Sem aceite: o resto da API recusa, mas "quem sou eu" responde.
            var r = await recepcao.GetAsync("/api/pacientes");
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Contains("Aceite os termos", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);
            Assert.Equal(HttpStatusCode.OK, (await recepcao.GetAsync("/api/auth/eu")).StatusCode);

            // Aceitar o contrato não cabe à recepção.
            Assert.Equal(HttpStatusCode.Conflict, (await recepcao.PostAsJsonAsync("/api/legal/aceites", new { documentoIds = new[] { contrato.Id } })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await recepcao.PostAsJsonAsync("/api/legal/aceites",
                new { documentoIds = new[] { termos.Id, privacidade.Id } })).StatusCode);
            Assert.Empty((await recepcao.GetFromJsonAsync<Pendencias>("/api/legal/pendencias"))!.Pendentes);
            Assert.Equal(HttpStatusCode.OK, (await recepcao.GetAsync("/api/pacientes")).StatusCode);

            // Versão nova dos termos: volta a pedir o aceite, só dela.
            var termos2 = (await (await PublicarAsync("termos_uso", marca + "-2")).Content.ReadFromJsonAsync<Doc>())!;
            // O operador vê as versões, qual vale e quantas pessoas ainda não aceitaram.
            async Task<HttpResponseMessage> Publicados(string? chave)
            {
                var pedido = new HttpRequestMessage(HttpMethod.Get, "/api/admin/documentos-legais");
                if (chave is not null) pedido.Headers.Add("X-Chave-Admin", chave);
                return await api.CreateClient().SendAsync(pedido);
            }
            Assert.Equal(HttpStatusCode.Unauthorized, (await Publicados(null)).StatusCode);
            var publicados = (await (await Publicados(ApiDeTeste.ChaveAdmin)).Content.ReadFromJsonAsync<List<Publicado>>())!;
            var v1 = publicados.Single(d => d.Id == termos.Id);
            var v2 = publicados.Single(d => d.Id == termos2.Id);
            Assert.Equal((false, 1, 0), (v1.Vigente, v1.Aceites, v1.Faltam));
            Assert.True(v2 is { Vigente: true, Aceites: 0, Faltam: >= 3 });
            var depois = (await recepcao.GetFromJsonAsync<Pendencias>("/api/legal/pendencias"))!;
            Assert.Equal(termos2.Id, Assert.Single(depois.Pendentes).Id);

            (await dono.PostAsJsonAsync("/api/legal/aceites", new { documentoIds = new[] { termos2.Id, privacidade.Id, contrato.Id } })).EnsureSuccessStatusCode();
            var aceites = (await dono.GetFromJsonAsync<List<Aceite>>("/api/legal/aceites"))!;
            Assert.Equal(5, aceites.Count);
            Assert.Contains(aceites, a => a.Tipo == "contrato_operador" && a.Papel == "dono");

            await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
            Assert.Equal(5, await db.EventosAcesso.CountAsync(e => e.Acao == AcoesTrilha.DocumentoLegalAceito));
            Assert.All(await db.AceitesLegais.ToListAsync(), a => Assert.NotNull(a.Ip));
        }
        finally
        {
            await LimparDocumentosAsync(marca);
        }
    }

    [Fact]
    public async Task O_CONSENTIMENTO_PARA_MENSAGEM_TEM_HISTORICO_QUE_NAO_SE_APAGA()
    {
        var c = await Semente.ClinicaAsync("LgpdConsent");
        var dono = await api.ComoAsync(c.Dono.Email);
        var chave = CanonicalizadorTelefone.Chave("5584988887777");
        long conversaId;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var qr = new Conexao
            {
                ClinicaId = c.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}",
                Status = StatusConexao.Conectado
            };
            db.Conexoes.Add(qr);
            await db.SaveChangesAsync();
            var conv = new Conversa
            {
                ClinicaId = c.Id, ConexaoId = qr.Id, Telefone = "5584988887777", TelefoneChave = chave, NomePerfil = "Maria",
                UltimaEntradaEm = DateTime.UtcNow, UltimaMensagemEm = DateTime.UtcNow, CriadoEm = DateTime.UtcNow
            };
            db.Conversas.Add(conv);
            await db.SaveChangesAsync();
            conversaId = conv.Id;
        }
        var pac = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Maria Lima", telefone = "(84) 98888-7777" }))
            .Content.ReadFromJsonAsync<Pac>())!;

        (await dono.PutAsJsonAsync($"/api/conversas/{conversaId}/opt-out", new { ativo = true, motivo = "pediu por telefone" })).EnsureSuccessStatusCode();
        var p = (await dono.GetFromJsonAsync<Privacidade>($"/api/pacientes/{pac.Id}/privacidade"))!;
        Assert.True(p.NaoQuerMensagem);
        (await dono.PutAsJsonAsync($"/api/conversas/{conversaId}/opt-out", new { ativo = false })).EnsureSuccessStatusCode();

        p = (await dono.GetFromJsonAsync<Privacidade>($"/api/pacientes/{pac.Id}/privacidade"))!;
        Assert.False(p.NaoQuerMensagem);
        Assert.Equal(["voltou_a_receber", "nao_quer_mensagem"], p.Historico.Select(h => h.Acao).ToList());
        Assert.Equal("pediu por telefone", p.Historico[1].Motivo);
        Assert.NotNull(p.Historico[1].Usuario);

        // Outra clínica: o paciente não existe lá.
        var outra = await Semente.ClinicaAsync("LgpdConsentB");
        var donoB = await api.ComoAsync(outra.Dono.Email);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/pacientes/{pac.Id}/privacidade")).StatusCode);
    }

    [Fact]
    public async Task PEDIDO_DO_TITULAR_TEM_PRAZO_E_SO_O_DONO_CONCLUI()
    {
        var c = await Semente.ClinicaAsync("LgpdPedido");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        var pac = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome = "João Prado" })).Content.ReadFromJsonAsync<Pac>())!;

        var s = (await (await recepcao.PostAsJsonAsync("/api/lgpd/solicitacoes",
            new { pacienteId = pac.Id, tipo = "acesso", contato = "joao@exemplo.com", detalhe = "quer cópia dos dados" }))
            .Content.ReadFromJsonAsync<Solicitacao>())!;
        Assert.Equal("João Prado", s.Nome);
        Assert.Equal("aberta", s.Estado);
        Assert.False(s.Vencida);
        Assert.Equal(DateTime.Parse(s.RecebidaEm).AddDays(15), DateTime.Parse(s.PrazoEm));
        Assert.Equal(HttpStatusCode.BadRequest, (await recepcao.PostAsJsonAsync("/api/lgpd/solicitacoes", new { nome = "X", tipo = "apagar_tudo" })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PostAsJsonAsync($"/api/lgpd/solicitacoes/{s.Id}/concluir", new { atendida = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync($"/api/lgpd/solicitacoes/{s.Id}/concluir", new { atendida = false })).StatusCode);
        var feita = (await (await dono.PostAsJsonAsync($"/api/lgpd/solicitacoes/{s.Id}/concluir", new { atendida = true, resposta = "Enviado por e-mail." }))
            .Content.ReadFromJsonAsync<Solicitacao>())!;
        Assert.Equal("atendida", feita.Estado);
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync($"/api/lgpd/solicitacoes/{s.Id}/concluir", new { atendida = true })).StatusCode);

        // Vencida: prazo no passado e ainda aberta.
        var velha = (await (await recepcao.PostAsJsonAsync("/api/lgpd/solicitacoes", new { nome = "Ana Sem Cadastro", tipo = "informacao" }))
            .Content.ReadFromJsonAsync<Solicitacao>())!;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
            await db.SolicitacoesTitular.Where(x => x.Id == velha.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.PrazoEm, DateTime.UtcNow.AddDays(-1)));
        var abertas = (await recepcao.GetFromJsonAsync<List<Solicitacao>>("/api/lgpd/solicitacoes?estado=aberta"))!;
        Assert.True(Assert.Single(abertas).Vencida);

        var b = await Semente.ClinicaAsync("LgpdPedidoB");
        var donoB = await api.ComoAsync(b.Dono.Email);
        Assert.Empty((await donoB.GetFromJsonAsync<List<Solicitacao>>("/api/lgpd/solicitacoes"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await donoB.PostAsJsonAsync($"/api/lgpd/solicitacoes/{velha.Id}/concluir", new { atendida = true })).StatusCode);
    }

    [Fact]
    public async Task PEDIDO_COM_CONTATO_GUIADO_E_PRAZO_CALCULADO_PELO_SERVIDOR()
    {
        var c = await Semente.ClinicaAsync("LgpdContatoGuiado");
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);

        var prazo = (await recepcao.GetFromJsonAsync<Prazo>("/api/lgpd/solicitacoes/prazo"))!;
        Assert.Equal(15, prazo.Dias);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}$", prazo.ResponderAte);

        var zap = (await (await recepcao.PostAsJsonAsync("/api/lgpd/solicitacoes",
            new { nome = "Rita Lima", tipo = "acesso", canal = "whatsapp", contato = "84988887777" })).Content.ReadFromJsonAsync<Solicitacao>())!;
        Assert.Equal("WhatsApp (84) 98888-7777", zap.Contato);
        var mail = (await (await recepcao.PostAsJsonAsync("/api/lgpd/solicitacoes",
            new { nome = "Rita Lima", tipo = "acesso", canal = "email", contato = " Rita@Exemplo.com " })).Content.ReadFromJsonAsync<Solicitacao>())!;
        Assert.Equal("E-mail rita@exemplo.com", mail.Contato);

        foreach (var (canal, contato) in new[] { ("whatsapp", "9888"), ("whatsapp", ""), ("email", "rita@"), ("sms", "84988887777") })
        {
            var r = await recepcao.PostAsJsonAsync("/api/lgpd/solicitacoes", new { nome = "Rita Lima", tipo = "acesso", canal, contato });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        }
    }

    private sealed record Prazo(int Dias, string ResponderAte);

    [Fact]
    public async Task EXPORTA_TUDO_E_ANONIMIZA_SO_QUEM_NUNCA_FOI_ATENDIDO()
    {
        var c = await Semente.ClinicaAsync("LgpdExporta");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        var prof = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia", duracaoPadraoMinutos = 30 })).Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{prof.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "18:00" })
        })).EnsureSuccessStatusCode();
        var dia = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10).ToString("yyyy-MM-dd");

        var atendido = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Carla Atendida", telefone = "(84) 98111-2233", cpf = (string?)null }))
            .Content.ReadFromJsonAsync<Pac>())!;
        var consulta = (await (await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof.Id, pacienteId = atendido.Id, inicio = $"{dia}T09:00" }))
            .Content.ReadFromJsonAsync<Consulta>())!;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
            await db.Consultas.Where(x => x.Id == consulta.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoConsulta.Atendida));

        // Exportar é do dono; a resposta é um anexo sem cache e traz a consulta.
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync($"/api/pacientes/{atendido.Id}/exportacao")).StatusCode);
        var exp = await dono.GetAsync($"/api/pacientes/{atendido.Id}/exportacao");
        Assert.Equal(HttpStatusCode.OK, exp.StatusCode);
        Assert.Contains("attachment", exp.Content.Headers.ContentDisposition?.ToString() ?? exp.Headers.GetValues("Content-Disposition").First());
        Assert.Equal("no-store", exp.Headers.CacheControl?.ToString());
        var json = await exp.Content.ReadAsStringAsync();
        Assert.Contains("Carla Atendida", json);
        Assert.Contains("Dra. Lia", json);
        Assert.Contains("atendida", json);

        // Atendido: o cadastro fica (retenção do prontuário).
        var priv = (await dono.GetFromJsonAsync<Privacidade>($"/api/pacientes/{atendido.Id}/privacidade"))!;
        Assert.False(priv.PodeAnonimizar);
        Assert.Contains("20 anos", priv.MotivoNaoAnonimiza);
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync($"/api/pacientes/{atendido.Id}/anonimizar", null)).StatusCode);

        // Com consulta marcada: cancelar antes.
        var marcado = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Davi Marcado" })).Content.ReadFromJsonAsync<Pac>())!;
        (await dono.PostAsJsonAsync("/api/consultas", new { profissionalId = prof.Id, pacienteId = marcado.Id, inicio = $"{dia}T10:00" })).EnsureSuccessStatusCode();
        var r = await dono.PostAsync($"/api/pacientes/{marcado.Id}/anonimizar", null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("cancele", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        // Nunca atendido: anonimiza, e só o dono.
        var livre = (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome = "Eva Livre", telefone = "(84) 98111-4455", email = "eva@exemplo.com" }))
            .Content.ReadFromJsonAsync<Pac>())!;
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PostAsync($"/api/pacientes/{livre.Id}/anonimizar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await dono.PostAsync($"/api/pacientes/{livre.Id}/anonimizar", null)).StatusCode);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
        {
            var p = await db.Pacientes.SingleAsync(x => x.Id == livre.Id);
            Assert.StartsWith("Paciente anonimizado", p.Nome);
            Assert.Null(p.Telefone);
            Assert.Null(p.Email);
            Assert.False(p.Ativo);
            Assert.Equal(1, await db.EventosAcesso.CountAsync(e => e.Acao == AcoesTrilha.PacienteAnonimizado));
            Assert.Equal(1, await db.EventosAcesso.CountAsync(e => e.Acao == AcoesTrilha.PacienteExportado));
        }
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync($"/api/pacientes/{livre.Id}/anonimizar", null)).StatusCode);
    }

    [Fact]
    public async Task ENCARREGADO_E_DO_DONO_E_PEDE_NOME_E_CONTATO_JUNTOS()
    {
        var c = await Semente.ClinicaAsync("LgpdEncarregado");
        var dono = await api.ComoAsync(c.Dono.Email);
        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.PutAsJsonAsync("/api/lgpd/encarregado", new { nome = "X", contato = "x@x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync("/api/lgpd/encarregado", new { nome = "Só nome" })).StatusCode);
        (await dono.PutAsJsonAsync("/api/lgpd/encarregado", new { nome = "Dra. Paula", contato = "privacidade@clinica.com" })).EnsureSuccessStatusCode();
        Assert.Contains("Paula", await recepcao.GetStringAsync("/api/lgpd/encarregado"));
    }
}
