using System.Net;
using System.Net.Http.Json;
using CareIn.Core.Entidades;
using CareIn.Core.Planos;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 4, BLOCO 5: PLANOS E COBRANÇA =====================
///
/// Piloto grátis com prazo do operador; plano pago sem preço inventado; preço só do servidor; webhook
/// que confere assinatura e valor antes de liberar; vencido perde o automático e nada mais.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class PlanosHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Resumo(string Plano, string Codigo, bool Gratuito, string Estado, string? VenceEm, bool EnviaAutomatico, bool Avisar);
    private sealed record Linha(long Id, Resumo? Plano);
    private sealed record PlanoCat(long Id, string Codigo, string Nome, bool Gratuito, int? PrecoMensalCentavos, bool WhatsappOficial, int LimiteConexoes, bool Ativo, int Clinicas);
    private sealed record Cob(long Id, int ValorCentavos, string Situacao, string CriadaEm, string? PagaEm, string? UrlPagamento, string? VenceEm);
    private sealed record DaClinica(Resumo Resumo, int? PrecoMensalCentavos, bool PodePagar, string? Aviso, List<Cob> Cobrancas,
        string? DocumentoCobranca, bool Assinado);
    private sealed record Recusa(string Erro);
    private sealed record Uso(int Numeros, int LimiteNumeros, int NumerosOficiais, bool OficialLiberado, string OficialTexto,
        string Lembretes, string LembretesTexto, string? AoAcabar, Envio? LembretesSituacao);
    private sealed record Envio(string Codigo, string Texto, string? Rota);
    private sealed record TelaComUso(Resumo Resumo, Uso Uso);

    [Fact]
    public async Task USO_DO_PLANO_NAO_DIZ_LEMBRETES_SAINDO_COM_OS_LEMBRETES_DESLIGADOS()
    {
        var c = await Semente.ClinicaAsync("PlUso");
        var dono = await api.ComoAsync(c.Dono.Email);
        var tela = (await dono.GetFromJsonAsync<TelaComUso>("/api/plano"))!;
        Assert.True(tela.Resumo.EnviaAutomatico);
        Assert.Equal(("desligados", 0, 0, false), (tela.Uso.Lembretes, tela.Uso.Numeros, tela.Uso.NumerosOficiais, tela.Uso.OficialLiberado));
        Assert.Contains("desligados na clínica", tela.Uso.LembretesTexto);
        Assert.Contains("não faz parte do seu plano", tela.Uso.OficialTexto);
        Assert.Contains("ainda não tem data", tela.Uso.AoAcabar);

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.Conexoes.Add(new Conexao
            {
                ClinicaId = c.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}",
                Status = StatusConexao.Conectado
            });
            await db.SaveChangesAsync();
        }
        (await dono.PutAsJsonAsync("/api/lembretes/configuracao", new
        {
            ativo = true, vesperaAtivo = true, duasHorasAtivo = true, conexaoId = (long?)null, modeloVesperaId = (long?)null,
            modeloDuasHorasId = (long?)null, janelaInicio = "08:00", janelaFim = "20:00"
        })).EnsureSuccessStatusCode();
        var fim = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd");
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano",
            new { planoId = await PilotoIdAsync(), pilotoAte = fim })).EnsureSuccessStatusCode();
        tela = (await dono.GetFromJsonAsync<TelaComUso>("/api/plano"))!;
        Assert.Equal(("saindo", 1), (tela.Uso.Lembretes, tela.Uso.Numeros));
        Assert.Contains($"em {fim[8..10]}/{fim[5..7]}/{fim[..4]}", tela.Uso.AoAcabar);

        // O número caiu: o cartão não continua dizendo "Ligados", e leva a onde se corrige.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
        {
            (await db.Conexoes.SingleAsync()).Status = StatusConexao.Desconectado;
            await db.SaveChangesAsync();
        }
        tela = (await dono.GetFromJsonAsync<TelaComUso>("/api/plano"))!;
        Assert.Equal("nao_enviando", tela.Uso.Lembretes);
        Assert.Equal(("nao_envia", "/conexoes"), (tela.Uso.LembretesSituacao!.Codigo, tela.Uso.LembretesSituacao.Rota));
        Assert.StartsWith("Ligados, mas não enviando", tela.Uso.LembretesSituacao.Texto);

        // Piloto vencido: o plano para o envio, mesmo com os lembretes ligados na clínica.
        var ontem = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd");
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano",
            new { planoId = await PilotoIdAsync(), pilotoAte = ontem })).EnsureSuccessStatusCode();
        tela = (await dono.GetFromJsonAsync<TelaComUso>("/api/plano"))!;
        Assert.Equal(("parados", (string?)null), (tela.Uso.Lembretes, tela.Uso.AoAcabar));
    }

    private async Task<long> PilotoIdAsync() =>
        (await (await Operador(HttpMethod.Get, "/api/admin/operador/planos")).Content.ReadFromJsonAsync<List<PlanoCat>>())!
            .Single(p => p.Codigo == "piloto").Id;

    private Task<HttpResponseMessage> Operador(HttpMethod metodo, string rota, object? corpo = null)
    {
        var p = new HttpRequestMessage(metodo, rota);
        if (corpo is not null) p.Content = JsonContent.Create(corpo);
        p.Headers.Add("X-Chave-Admin", ApiDeTeste.ChaveAdmin);
        return api.CreateClient().SendAsync(p);
    }

    /// <summary>Um aviso no formato do Asaas, com o token no cabeçalho `asaas-access-token`.</summary>
    private Task<HttpResponseMessage> Webhook(string evento, string idPagamento, string? assinatura, decimal valor,
        string? token = ApiDeTeste.SegredoCobranca, DateOnly? vencimento = null)
    {
        var corpo = new
        {
            id = "evt_" + Guid.NewGuid().ToString("N"), @event = evento,
            payment = new { id = idPagamento, subscription = assinatura, value = valor, dueDate = (vencimento ?? new DateOnly(2027, 1, 10)).ToString("yyyy-MM-dd"), status = "RECEIVED",
                invoiceUrl = "https://sandbox.asaas.com/i/" + idPagamento }
        };
        var p = new HttpRequestMessage(HttpMethod.Post, "/api/webhook/cobranca") { Content = JsonContent.Create(corpo) };
        if (token is not null) p.Headers.Add(TokenWebhookCobranca.Cabecalho, token);
        return api.CreateClient().SendAsync(p);
    }

    private async Task<PlanoCat> PlanoPagoAsync(int? preco)
    {
        var sufixo = Guid.NewGuid().ToString("N")[..8];
        var r = await Operador(HttpMethod.Post, "/api/admin/operador/planos", new
        {
            codigo = $"essencial-{sufixo}", nome = $"Essencial {sufixo}", descricao = "Teste", gratuito = false,
            precoMensalCentavos = preco, whatsappOficial = true, limiteConexoes = 8, ativo = true
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<PlanoCat>())!;
    }

    [Fact]
    public async Task CLINICA_NASCE_NO_PILOTO_E_O_OPERADOR_DEFINE_O_PRAZO()
    {
        var c = await Semente.ClinicaAsync("PlPil");
        var lista = (await (await Operador(HttpMethod.Get, "/api/admin/operador/clinicas")).Content.ReadFromJsonAsync<List<Linha>>())!;
        var plano = Assert.Single(lista, l => l.Id == c.Id).Plano!;
        Assert.Equal(("piloto", "piloto", null), (plano.Codigo, plano.Estado, plano.VenceEm));
        Assert.True(plano.EnviaAutomatico);

        var piloto = (await (await Operador(HttpMethod.Get, "/api/admin/operador/planos")).Content.ReadFromJsonAsync<List<PlanoCat>>())!
            .Single(p => p.Codigo == "piloto");
        Assert.True(piloto.Gratuito);
        Assert.Null(piloto.PrecoMensalCentavos);

        var fim = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd");
        var r = await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = piloto.Id, pilotoAte = fim });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var resumo = (await r.Content.ReadFromJsonAsync<Resumo>())!;
        Assert.Equal(fim, resumo.VenceEm);
        Assert.True(resumo.Avisar);   // a menos de 7 dias do fim

        var dono = await api.ComoAsync(c.Dono.Email);
        var tela = (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!;
        Assert.Equal("piloto", tela.Resumo.Estado);
        Assert.Contains("piloto termina", tela.Aviso);
        Assert.False(tela.PodePagar);
        // Piloto não cobra.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync("/api/plano/assinatura", null)).StatusCode);

        var recepcao = await api.ComoAsync(c.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/plano")).StatusCode);
        // O token da clínica não mexe em plano.
        Assert.Equal(HttpStatusCode.Unauthorized, (await dono.PutAsJsonAsync($"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = piloto.Id })).StatusCode);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        Assert.True(await db.EventosAcesso.AnyAsync(e => e.Acao == AcoesTrilha.PlanoDaClinicaAlterado));
    }

    [Fact]
    public async Task PLANO_PAGO_SEM_PRECO_NAO_COBRA()
    {
        var c = await Semente.ClinicaAsync("PlSemPreco");
        var plano = await PlanoPagoAsync(null);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        var dono = await api.ComoAsync(c.Dono.Email);
        var tela = (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!;
        Assert.False(tela.PodePagar);
        // Ainda não pagou: plano pago sem pagamento não envia automático.
        Assert.Equal("vencido", tela.Resumo.Estado);
        var r = await dono.PostAsync("/api/plano/assinatura", null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);

        // Preço inválido é recusado no catálogo.
        var ruim = await Operador(HttpMethod.Post, "/api/admin/operador/planos", new
        {
            codigo = "gratis-com-preco", nome = "Grátis com preço", gratuito = true, precoMensalCentavos = 100, whatsappOficial = false, limiteConexoes = 5
        });
        Assert.Equal(HttpStatusCode.BadRequest, ruim.StatusCode);
    }

    [Fact]
    public async Task ASSINATURA_NO_ASAAS_SO_LIBERA_COM_TOKEN_VALIDO_E_O_VALOR_CONTRATADO()
    {
        var c = await Semente.ClinicaAsync("PlWebhook");
        var plano = await PlanoPagoAsync(19900);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        var dono = await api.ComoAsync(c.Dono.Email);

        // Sem CPF/CNPJ não assina; documento inválido é recusado.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync("/api/plano/assinatura", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PutAsJsonAsync("/api/plano/documento-cobranca", new { documento = "11.111.111/1111-11" })).StatusCode);
        (await dono.PutAsJsonAsync("/api/plano/documento-cobranca", new { documento = "11.222.333/0001-81" })).EnsureSuccessStatusCode();

        var primeira = (await (await dono.PostAsync("/api/plano/assinatura", null)).Content.ReadFromJsonAsync<Cob>())!;
        Assert.Equal(19900, primeira.ValorCentavos);
        Assert.Equal("pendente", primeira.Situacao);
        Assert.StartsWith("https://sandbox.asaas.com/i/", primeira.UrlPagamento);
        // Repetir não cria outra assinatura no gateway.
        (await dono.PostAsync("/api/plano/assinatura", null)).EnsureSuccessStatusCode();
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        Assert.Equal((19900, "11222333000181"), gw.Assinaturas.Where(x => x.ClinicaId == c.Id).Select(x => (x.Valor, x.Documento)).Single());

        string assinatura, pagamento;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            assinatura = (await db.AssinaturasClinica.IgnoreQueryFilters().SingleAsync(a => a.ClinicaId == c.Id)).AssinaturaNoGateway!;
            pagamento = await db.Cobrancas.IgnoreQueryFilters().Where(x => x.Id == primeira.Id).Select(x => x.IdNoGateway!).SingleAsync();
        }

        async Task<DaClinica> Tela() => (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!;
        Assert.True((await Tela()).Assinado);
        Assert.False((await Tela()).PodePagar);

        // Token inválido ou ausente: 401 e nada muda.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook("PAYMENT_RECEIVED", pagamento, assinatura, 199m, token: "errado-errado-errado-errado-errado-00")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook("PAYMENT_RECEIVED", pagamento, assinatura, 199m, token: null)).StatusCode);
        Assert.Equal("vencido", (await Tela()).Resumo.Estado);

        // Valor diferente do contratado: responde 200 (o Asaas pausa a fila depois de 15 falhas), mas NÃO libera.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", pagamento, assinatura, 1.00m)).StatusCode);
        Assert.Equal("vencido", (await Tela()).Resumo.Estado);

        // Assinatura que não é nossa: 200, nada muda.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", "pay_x", "sub_de_outro", 199m)).StatusCode);

        // O certo libera um mês.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", pagamento, assinatura, 199.00m)).StatusCode);
        var tela = await Tela();
        Assert.Equal("em_dia", tela.Resumo.Estado);
        Assert.True(tela.Resumo.EnviaAutomatico);
        Assert.Equal("paga", tela.Cobrancas.Single(x => x.Id == primeira.Id).Situacao);

        DateTime? pagoAte;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            pagoAte = await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.Id).Select(a => a.PagoAte).SingleAsync();
        Assert.InRange(pagoAte!.Value, DateTime.UtcNow.AddDays(27), DateTime.UtcNow.AddDays(32));

        // CONFIRMED depois de RECEIVED não paga duas vezes.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CONFIRMED", pagamento, assinatura, 199m)).StatusCode);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            Assert.Equal(pagoAte, await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.Id).Select(a => a.PagoAte).SingleAsync());

        // O mês seguinte: PAYMENT_CREATED entra como pendente, com o link do Asaas.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", "pay_mes2_" + c.Id, assinatura, 199m)).StatusCode);
        Assert.Contains((await Tela()).Cobrancas, x => x.Situacao == "pendente" && x.UrlPagamento!.EndsWith("pay_mes2_" + c.Id));

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
        {
            var acoes = await db.EventosAcesso.Select(e => e.Acao).ToListAsync();
            Assert.Contains(AcoesTrilha.CobrancaCriada, acoes);
            Assert.Contains(AcoesTrilha.CobrancaRecusada, acoes);
            Assert.Single(acoes, a => a == AcoesTrilha.CobrancaPaga);
        }
    }

    [Fact]
    public async Task TROCAR_DE_PLANO_ENCERRA_A_ASSINATURA_DO_GATEWAY_E_O_NOVO_PRECO_VALE_NA_PROXIMA()
    {
        var c = await Semente.ClinicaAsync("PlTroca");
        var plano = await PlanoPagoAsync(15000);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        var dono = await api.ComoAsync(c.Dono.Email);
        (await dono.PutAsJsonAsync("/api/plano/documento-cobranca", new { documento = "529.982.247-25" })).EnsureSuccessStatusCode();
        (await dono.PostAsync("/api/plano/assinatura", null)).EnsureSuccessStatusCode();
        string antiga;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            antiga = (await db.AssinaturasClinica.IgnoreQueryFilters().SingleAsync(a => a.ClinicaId == c.Id)).AssinaturaNoGateway!;

        var outro = await PlanoPagoAsync(25000);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = outro.Id })).EnsureSuccessStatusCode();
        Assert.Contains(antiga, api.Services.GetRequiredService<GatewayDeTeste>().Canceladas);

        var nova = (await (await dono.PostAsync("/api/plano/assinatura", null)).Content.ReadFromJsonAsync<Cob>())!;
        Assert.Equal(25000, nova.ValorCentavos);
        var tela = (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!;
        Assert.Equal(["cancelada", "pendente"], tela.Cobrancas.Select(x => x.Situacao).Order());
    }

    [Fact]
    public async Task OPERADOR_TROCA_O_PLANO_E_NADA_DO_ANTIGO_CONTINUA_COBRANDO()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlTrocaAgendada", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 2544m)).StatusCode);
        (await dono.PutAsJsonAsync("/api/plano/periodicidade", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        // Um adicional do ano à vista em aberto, e crédito parado na clínica.
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Avulso" })).EnsureSuccessStatusCode();
        string avulsa;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            avulsa = await db.Cobrancas.IgnoreQueryFilters().Where(c => c.ClinicaId == clinica && c.Tipo == TipoCobranca.AdicionalAnual)
                .Select(c => c.IdNoGateway!).SingleAsync();
            (await db.AssinaturasClinica.IgnoreQueryFilters().SingleAsync(a => a.ClinicaId == clinica)).CreditoCentavos = 7500;
            await db.SaveChangesAsync();
        }
        var antes = await AssinaturaAsync(clinica);
        var agendada = antes.ProximaAssinaturaNoGateway!;

        var outro = await PlanoPagoAsync(30000);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{clinica}/plano", new { planoId = outro.Id })).EnsureSuccessStatusCode();

        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        Assert.Contains(sub, gw.Canceladas);
        Assert.Contains(agendada, gw.Canceladas);
        Assert.Contains(avulsa, gw.PagamentosRemovidos);
        var a = await AssinaturaAsync(clinica);
        Assert.Equal((outro.Id, (string?)null, (string?)null, (int?)null, (Periodicidade?)null, (int?)null),
            (a.PlanoId, a.AssinaturaNoGateway, a.ProximaAssinaturaNoGateway, a.ProximoValorCentavos, a.ProximaPeriodicidade, a.PrecoMensalContratadoCentavos));
        Assert.Equal(antes.PagoAte, a.PagoAte);   // o que já pagou continua valendo
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            Assert.False(await db.Cobrancas.IgnoreQueryFilters().AnyAsync(c => c.ClinicaId == clinica && c.Situacao == SituacaoCobranca.Pendente));

        // O crédito não se perde: abate a primeira mensalidade do plano novo.
        var nova = (await (await dono.PostAsync("/api/plano/assinatura", null)).Content.ReadFromJsonAsync<Cob>())!;
        Assert.Equal(30000 - 7500, nova.ValorCentavos);
        Assert.Equal(0, (await AssinaturaAsync(clinica)).CreditoCentavos);
    }

    [Fact]
    public async Task PRECO_NOVO_DO_CATALOGO_NAO_MUDA_O_DE_QUEM_JA_ASSINOU()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlPrecoContratado", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", new
        {
            codigo = plano.Codigo, nome = plano.Nome, gratuito = false, precoMensalCentavos = 39900, whatsappOficial = true,
            limiteConexoes = 3, ativo = true, profissionaisIncluidos = 1, precoProfissionalAdicionalCentavos = 5900,
            precoAnualParcelaCentavos = 35000, precoAnualProfissionalAdicionalCentavos = 5500
        })).EnsureSuccessStatusCode();

        // Entra um profissional: soma o adicional CONTRATADO ao preço contratado.
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Contratado" })).EnsureSuccessStatusCode();
        Assert.Equal(24900 + 2900, (await AssinaturaAsync(clinica)).ValorContratadoCentavos);
        Assert.Equal(24900 + 2900, (await dono.GetFromJsonAsync<ValorTela>("/api/plano"))!.ValorMensalCentavos);

        // Quem assina depois paga o preço novo.
        var (outra, idOutra) = await ClinicaComProfissionaisAsync("PlPrecoNovo", plano, 1);
        (await outra.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        Assert.Equal(39900, (await AssinaturaAsync(idOutra)).ValorContratadoCentavos);
    }

    [Fact]
    public async Task ANUAL_AGENDADO_ACOMPANHA_OS_PROFISSIONAIS_NO_VALOR_DO_ANUAL()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlAnualAgendado", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 249m)).StatusCode);
        (await dono.PutAsJsonAsync("/api/plano/periodicidade", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();

        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. No Anual" })).EnsureSuccessStatusCode();
        var esperado = 12 * (21200 + 2500);
        var a = await AssinaturaAsync(clinica);
        Assert.Equal((esperado, 24900 + 2900), (a.ProximoValorCentavos, a.ValorContratadoCentavos));

        // A anuidade que já estava em aberto acompanha, e o pagamento dela é aceito.
        var proxima = a.ProximaAssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{proxima}_1", proxima, esperado / 100m)).StatusCode);
        Assert.Equal((proxima, Periodicidade.AnualAVista), ((await AssinaturaAsync(clinica)) is var d ? (d.AssinaturaNoGateway, d.Periodicidade) : default));
    }

    private sealed record Prof(long Id, string Nome, string Cor, int DuracaoPadraoMinutos, bool Ativo);
    private sealed record Limites(int? LimiteProfissionais, int ProfissionaisAtivos);

    [Fact]
    public async Task CATALOGO_NASCE_COM_CONSULTORIO_E_CLINICA()
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var c = await db.Planos.SingleAsync(p => p.Codigo == "consultorio");
        Assert.Equal((14900, false, 1, (int?)2, (int?)2, (int?)null, (int?)12700),
            (c.PrecoMensalCentavos!.Value, c.WhatsappOficial, c.LimiteConexoes, c.LimiteProfissionais, c.ProfissionaisIncluidos,
             c.PrecoProfissionalAdicionalCentavos, c.PrecoAnualParcelaCentavos));
        var k = await db.Planos.SingleAsync(p => p.Codigo == "clinica");
        Assert.Equal((24900, true, 3, (int?)null, (int?)5, (int?)2900, (int?)21200),
            (k.PrecoMensalCentavos!.Value, k.WhatsappOficial, k.LimiteConexoes, k.LimiteProfissionais, k.ProfissionaisIncluidos,
             k.PrecoProfissionalAdicionalCentavos, k.PrecoAnualParcelaCentavos));
        // R$ 249 até 5; acima, +R$ 29 por profissional.
        Assert.Equal([24900, 24900, 24900 + 2900, 24900 + 3 * 2900], new[] { 1, 5, 6, 8 }.Select(n => k.ValorMensalCentavos(n)!.Value));
        Assert.Equal(14900, c.ValorMensalCentavos(2));
        Assert.Null(db.Planos.Single(p => p.Codigo == "piloto").ValorMensalCentavos(10));
    }

    private sealed record ValorTela(int? ValorMensalCentavos, int? ValorContratadoCentavos, int ProfissionaisAtivos);

    [Fact]
    public async Task PROFISSIONAL_ADICIONAL_ENTRA_NA_MENSALIDADE_E_NA_ASSINATURA_DO_GATEWAY()
    {
        var c = await Semente.ClinicaAsync("PlAdic");
        var dono = await api.ComoAsync(c.Dono.Email);
        var plano = await PlanoPagoAsync(24900);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", new
        {
            codigo = plano.Codigo, nome = plano.Nome, gratuito = false, precoMensalCentavos = 24900, whatsappOficial = true,
            limiteConexoes = 3, ativo = true, profissionaisIncluidos = 1, precoProfissionalAdicionalCentavos = 2900
        })).EnsureSuccessStatusCode();
        // Adicional sem "incluídos" é recusado.
        Assert.Equal(HttpStatusCode.BadRequest, (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", new
        {
            codigo = plano.Codigo, nome = plano.Nome, gratuito = false, precoMensalCentavos = 24900, whatsappOficial = true,
            limiteConexoes = 3, ativo = true, precoProfissionalAdicionalCentavos = 2900
        })).StatusCode);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).EnsureSuccessStatusCode();

        int Ativos() { using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }); return db.Profissionais.Count(p => p.Ativo); }
        while (Ativos() < 2)
            (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Prof " + Guid.NewGuid().ToString("N")[..6] })).EnsureSuccessStatusCode();
        var esperado = 24900 + (Ativos() - 1) * 2900;
        Assert.Equal(esperado, (await dono.GetFromJsonAsync<ValorTela>("/api/plano"))!.ValorMensalCentavos);

        (await dono.PutAsJsonAsync("/api/plano/documento-cobranca", new { documento = "529.982.247-25" })).EnsureSuccessStatusCode();
        var primeira = (await (await dono.PostAsync("/api/plano/assinatura", null)).Content.ReadFromJsonAsync<Cob>())!;
        Assert.Equal(esperado, primeira.ValorCentavos);

        // Mais um profissional: a assinatura no gateway e a mensalidade em aberto sobem +R$ 29.
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Adicional" })).EnsureSuccessStatusCode();
        string assinatura;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            assinatura = (await db.AssinaturasClinica.IgnoreQueryFilters().SingleAsync(a => a.ClinicaId == c.Id)).AssinaturaNoGateway!;
        Assert.Contains((assinatura, esperado + 2900), api.Services.GetRequiredService<GatewayDeTeste>().ValoresAlterados);
        var tela = (await dono.GetFromJsonAsync<ValorTela>("/api/plano"))!;
        Assert.Equal((esperado + 2900, esperado + 2900), (tela.ValorMensalCentavos!.Value, tela.ValorContratadoCentavos!.Value));
        var cobs = (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!.Cobrancas;
        Assert.Equal(esperado + 2900, cobs.Single(x => x.Id == primeira.Id).ValorCentavos);

        // O pagamento no valor antigo não libera; no novo, libera.
        string pagamento;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            pagamento = await db.Cobrancas.IgnoreQueryFilters().Where(x => x.Id == primeira.Id).Select(x => x.IdNoGateway!).SingleAsync();
        await Webhook("PAYMENT_RECEIVED", pagamento, assinatura, esperado / 100m);
        Assert.NotEqual("em_dia", (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!.Resumo.Estado);
        await Webhook("PAYMENT_RECEIVED", pagamento, assinatura, (esperado + 2900) / 100m);
        Assert.Equal("em_dia", (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!.Resumo.Estado);

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
            Assert.Contains(AcoesTrilha.CobrancaValorAlterado, await db.EventosAcesso.Select(e => e.Acao).ToListAsync());
    }

    [Fact]
    public async Task PLANO_LIMITA_OS_PROFISSIONAIS_ATIVOS_E_DESATIVAR_SEMPRE_PODE()
    {
        var c = await Semente.ClinicaAsync("PlProf");
        var dono = await api.ComoAsync(c.Dono.Email);
        var plano = await PlanoPagoAsync(14900);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", new
        {
            codigo = plano.Codigo, nome = plano.Nome, descricao = "Teste", gratuito = false, precoMensalCentavos = 14900,
            whatsappOficial = false, limiteConexoes = 5, ativo = true, limiteProfissionais = 2
        })).EnsureSuccessStatusCode();

        int Ativos() { using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }); return db.Profissionais.Count(p => p.Ativo); }
        // No piloto não há limite: a clínica pode ter quantos quiser (e quem já estava fica ao trocar de plano).
        while (Ativos() < 3)
            (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Prof " + Guid.NewGuid().ToString("N")[..6] })).EnsureSuccessStatusCode();
        // Ficar acima do plano novo não apaga nada, mas o operador vê antes: sem confirmar, o servidor recusa.
        var previa = (await (await Operador(HttpMethod.Post, $"/api/admin/operador/clinicas/{c.Id}/plano/previa", new { planoId = plano.Id }))
            .Content.ReadFromJsonAsync<Previa>())!;
        Assert.Contains("Tem 3 profissionais e o plano vai até 2", Assert.Single(Assert.Single(previa.Acima).Motivos));
        Assert.Contains(previa.Mudancas, m => m is { Item: "Profissionais", Antes: "Sem limite", Depois: "até 2" });
        Assert.Contains(previa.Mudancas, m => m is { Item: "Mensagens automáticas", Antes: "Liberadas pelo plano", Depois: "Bloqueadas pelo plano" });
        Assert.Equal(HttpStatusCode.Conflict, (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).StatusCode);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id, confirmarExcedente = true })).EnsureSuccessStatusCode();
        Assert.Equal(3, Ativos());

        var tela = (await dono.GetFromJsonAsync<Limites>("/api/plano"))!;
        Assert.Equal((2, 3), (tela.LimiteProfissionais, tela.ProfissionaisAtivos));

        var r = await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Excedente" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("até 2 profissionais", (await r.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        // Desativar sempre pode; com 2 ativos ainda não cabe um novo.
        var lista = (await dono.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!;
        var um = lista.First(p => p.Ativo);
        (await dono.PutAsJsonAsync($"/api/profissionais/{um.Id}", new { nome = um.Nome, duracaoPadraoMinutos = um.DuracaoPadraoMinutos, cor = um.Cor, ativo = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Excedente" })).StatusCode);
        // Reativar acima do limite é recusado; editar um ativo continua livre.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PutAsJsonAsync($"/api/profissionais/{um.Id}",
            new { nome = um.Nome, duracaoPadraoMinutos = um.DuracaoPadraoMinutos, cor = um.Cor, ativo = true })).StatusCode);
        var outro = lista.First(p => p.Ativo && p.Id != um.Id);
        (await dono.PutAsJsonAsync($"/api/profissionais/{outro.Id}", new { nome = outro.Nome + " Silva", duracaoPadraoMinutos = 40, cor = outro.Cor, ativo = true })).EnsureSuccessStatusCode();
        // Com 1 ativo, cabe mais um.
        var dois = lista.First(p => p.Ativo && p.Id != um.Id && p.Id != outro.Id);
        (await dono.PutAsJsonAsync($"/api/profissionais/{dois.Id}", new { nome = dois.Nome, duracaoPadraoMinutos = dois.DuracaoPadraoMinutos, cor = dois.Cor, ativo = false })).EnsureSuccessStatusCode();
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Cabe" })).EnsureSuccessStatusCode();
        Assert.Equal(2, Ativos());
    }

    private sealed record Mudanca(string Item, string Antes, string Depois);
    private sealed record Acima(long ClinicaId, string Clinica, List<string> Motivos);
    private sealed record Previa(List<Mudanca> Mudancas, List<string> Avisos, List<Acima> Acima);

    [Fact]
    public async Task EDITAR_PLANO_MOSTRA_O_QUE_MUDA_E_QUEM_PASSA_DO_LIMITE_ANTES_DE_SALVAR()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlPreviaEdicao", plano, 3);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        object Dados(int preco, int? teto, bool confirmar = false) => new
        {
            nome = plano.Nome, gratuito = false, precoMensalCentavos = preco, whatsappOficial = true, limiteConexoes = 3, ativo = true,
            profissionaisIncluidos = 1, precoProfissionalAdicionalCentavos = 2900, precoAnualParcelaCentavos = 21200,
            precoAnualProfissionalAdicionalCentavos = 2500, limiteProfissionais = teto, confirmarExcedente = confirmar
        };
        async Task<Previa> Ver(object d) =>
            (await (await Operador(HttpMethod.Post, $"/api/admin/operador/planos/{plano.Id}/previa", d)).Content.ReadFromJsonAsync<Previa>())!;

        // Nada mudou = nada a mostrar.
        var nada = await Ver(Dados(24900, null));
        Assert.Empty(nada.Mudancas);
        Assert.Empty(nada.Acima);

        var p = await Ver(Dados(29900, 2));
        Assert.Equal(["Preço por mês", "Profissionais"], p.Mudancas.Select(m => m.Item));
        Assert.Contains(p.Avisos, a => a.Contains("Uma clínica já assinou e continua no valor contratado"));
        Assert.Equal(clinica, Assert.Single(p.Acima).ClinicaId);
        // A prévia não grava, e salvar sem confirmar é recusado sem gravar.
        Assert.Equal(HttpStatusCode.Conflict, (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", Dados(29900, 2))).StatusCode);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            Assert.Equal((24900, (int?)null), (await db.Planos.Where(x => x.Id == plano.Id).Select(x => new { x.PrecoMensalCentavos, x.LimiteProfissionais }).SingleAsync())
                is var x1 ? (x1.PrecoMensalCentavos!.Value, x1.LimiteProfissionais) : default);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", Dados(29900, 2, confirmar: true))).EnsureSuccessStatusCode();
        // Já estava acima: editar outra coisa não pede confirmação de novo.
        Assert.Empty((await Ver(Dados(31900, 2))).Acima);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", Dados(31900, 2))).EnsureSuccessStatusCode();

        // Sem a chave, a prévia também não abre.
        var semChave = await api.CreateClient().PostAsJsonAsync($"/api/admin/operador/planos/{plano.Id}/previa", Dados(1, null));
        Assert.Equal(HttpStatusCode.Unauthorized, semChave.StatusCode);
    }

    [Fact]
    public async Task TROCAR_PLANO_DE_QUEM_JA_PAGOU_AVISA_O_QUE_ACONTECE_COM_A_COBRANCA()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlPreviaPaga", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 249m)).StatusCode);
        var outro = await PlanoPagoAsync(30000);
        var p = (await (await Operador(HttpMethod.Post, $"/api/admin/operador/clinicas/{clinica}/plano/previa", new { planoId = outro.Id }))
            .Content.ReadFromJsonAsync<Previa>())!;
        Assert.Contains(p.Avisos, a => a.StartsWith("A assinatura atual no Asaas"));
        Assert.Contains(p.Avisos, a => a.StartsWith("O que já foi pago continua valendo até"));
        Assert.DoesNotContain(p.Mudancas, m => m.Item == "Mensagens automáticas");   // pago_ate segue valendo
        Assert.Equal(sub, (await AssinaturaAsync(clinica)).AssinaturaNoGateway);      // a prévia não cancelou nada
    }

    private sealed record Opcao(long Id, string Nome, int ValorMensalCentavos, bool Cabe, string? Motivo);
    private sealed record PedidoDono(long PlanoId, string Plano, string Situacao, string? Resposta);
    private sealed record Venda(bool PodePedir, List<Opcao> Planos, PedidoDono? Pedido);
    private sealed record PedidoOp(long Id, long ClinicaId, string? PlanoAtual, long PlanoId, int? ValorMensalCentavos, string Quem,
        string? Observacao, string Situacao, string? Resposta);

    private async Task<PedidoOp?> PedidoDaAsync(long clinicaId) =>
        (await (await Operador(HttpMethod.Get, "/api/admin/operador/pedidos")).Content.ReadFromJsonAsync<List<PedidoOp>>())!
            .FirstOrDefault(p => p.ClinicaId == clinicaId);

    [Fact]
    public async Task DONO_NO_PILOTO_PEDE_UM_PLANO_E_O_OPERADOR_ATENDE_TROCANDO_O_PLANO()
    {
        var c = await Semente.ClinicaAsync("PlPedido");
        var outra = await Semente.ClinicaAsync("PlPedidoOutra");
        var dono = await api.ComoAsync(c.Dono.Email);
        var plano = await PlanoPagoAsync(19900);
        var venda = (await dono.GetFromJsonAsync<Venda>("/api/plano/venda"))!;
        Assert.True(venda.PodePedir);
        Assert.Null(venda.Pedido);
        Assert.Contains(venda.Planos, p => p.Id == plano.Id && p.ValorMensalCentavos == 19900 && p.Cabe);
        Assert.DoesNotContain(venda.Planos, p => p.Nome == "Piloto");

        var r = await dono.PostAsJsonAsync("/api/plano/pedido", new { planoId = plano.Id, observacao = "  Começar em janeiro " });
        r.EnsureSuccessStatusCode();
        Assert.Equal(("pendente", plano.Id), ((await r.Content.ReadFromJsonAsync<Venda>())!.Pedido is { } x ? (x.Situacao, x.PlanoId) : default));
        // Pedir não muda o plano, e só cabe um pedido por vez.
        Assert.Equal("piloto", (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!.Resumo.Codigo);
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync("/api/plano/pedido", new { planoId = plano.Id })).StatusCode);
        // A outra clínica não vê o pedido desta.
        Assert.Null((await (await api.ComoAsync(outra.Dono.Email)).GetFromJsonAsync<Venda>("/api/plano/venda"))!.Pedido);

        var pedido = (await PedidoDaAsync(c.Id))!;
        Assert.Equal(("pendente", "Piloto", plano.Id, 19900, "Começar em janeiro"),
            (pedido.Situacao, pedido.PlanoAtual, pedido.PlanoId, pedido.ValorMensalCentavos, pedido.Observacao));

        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        Assert.Equal("atendido", (await PedidoDaAsync(c.Id))!.Situacao);
        Assert.Null((await dono.GetFromJsonAsync<Venda>("/api/plano/venda"))!.Pedido);
        Assert.Equal(HttpStatusCode.Conflict, (await Operador(HttpMethod.Post, $"/api/admin/operador/pedidos/{pedido.Id}/recusa", new { motivo = "Tarde" })).StatusCode);
    }

    [Fact]
    public async Task PEDIDO_RECUSADO_MOSTRA_O_MOTIVO_AO_DONO_E_CANCELADO_SOME()
    {
        var c = await Semente.ClinicaAsync("PlRecusa");
        var dono = await api.ComoAsync(c.Dono.Email);
        var plano = await PlanoPagoAsync(19900);
        (await dono.PostAsJsonAsync("/api/plano/pedido", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        var id = (await PedidoDaAsync(c.Id))!.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await Operador(HttpMethod.Post, $"/api/admin/operador/pedidos/{id}/recusa", new { motivo = " " })).StatusCode);
        (await Operador(HttpMethod.Post, $"/api/admin/operador/pedidos/{id}/recusa", new { motivo = "Ligamos para combinar" })).EnsureSuccessStatusCode();
        var venda = (await dono.GetFromJsonAsync<Venda>("/api/plano/venda"))!;
        Assert.Equal(("recusado", "Ligamos para combinar"), (venda.Pedido!.Situacao, venda.Pedido.Resposta));

        // Recusado não impede pedir de novo; o dono pode cancelar.
        (await dono.PostAsJsonAsync("/api/plano/pedido", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        (await dono.DeleteAsync("/api/plano/pedido")).EnsureSuccessStatusCode();
        Assert.Null((await dono.GetFromJsonAsync<Venda>("/api/plano/venda"))!.Pedido);
        Assert.Equal(HttpStatusCode.NotFound, (await Operador(HttpMethod.Post, "/api/admin/operador/pedidos/999999999/recusa", new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/admin/operador/pedidos")).StatusCode);
    }

    [Fact]
    public async Task PLANO_FORA_DA_VENDA_SO_O_OPERADOR_USA()
    {
        var c = await Semente.ClinicaAsync("PlOculto");
        var dono = await api.ComoAsync(c.Dono.Email);
        var plano = await PlanoPagoAsync(19900);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", new
        {
            nome = plano.Nome, gratuito = false, precoMensalCentavos = 19900, whatsappOficial = true, limiteConexoes = 8, ativo = true, visivelNaVenda = false
        })).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await dono.GetFromJsonAsync<Venda>("/api/plano/venda"))!.Planos, p => p.Id == plano.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await dono.PostAsJsonAsync("/api/plano/pedido", new { planoId = plano.Id })).StatusCode);

        // Quem já assina também não vê nem troca para ele; o operador põe quem quiser.
        var atual = await PlanoPagoAsync(9900);
        var (assinante, _) = await ClinicaComProfissionaisAsync("PlOculto2", atual, 1);
        (await assinante.PutAsJsonAsync("/api/plano/documento-cobranca", new { documento = "529.982.247-25" })).EnsureSuccessStatusCode();
        (await assinante.PostAsJsonAsync("/api/plano/assinatura", new { })).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await assinante.GetFromJsonAsync<List<Upgrade>>("/api/plano/upgrades"))!, p => p.Id == plano.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await assinante.PutAsJsonAsync("/api/plano/troca", new { planoId = plano.Id })).StatusCode);
        var semPedido = (await assinante.GetFromJsonAsync<Venda>("/api/plano/venda"))!;
        Assert.False(semPedido.PodePedir);
        Assert.Equal(HttpStatusCode.Conflict, (await assinante.PostAsJsonAsync("/api/plano/pedido", new { planoId = atual.Id })).StatusCode);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).EnsureSuccessStatusCode();
    }

    private sealed record Cancelamento(string Periodicidade, int MesesUsados, int ValorCheioCentavos, int ValorPagoCentavos,
        int CobrarCentavos, int DevolverCentavos, string? UsaAte, bool Cancelado);

    /// <summary>Plano de teste no formato da Clínica: R$ 249 / anual 12x R$ 212; `incluidos` profissionais;
    /// adicional R$ 29 no mensal e R$ 25 no anual.</summary>
    private async Task<PlanoCat> PlanoAnualAsync(int incluidos)
    {
        var plano = await PlanoPagoAsync(24900);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", new
        {
            codigo = plano.Codigo, nome = plano.Nome, gratuito = false, precoMensalCentavos = 24900, whatsappOficial = true,
            limiteConexoes = 3, ativo = true, profissionaisIncluidos = incluidos, precoProfissionalAdicionalCentavos = 2900,
            precoAnualParcelaCentavos = 21200, precoAnualProfissionalAdicionalCentavos = 2500
        })).EnsureSuccessStatusCode();
        return plano;
    }

    private async Task<(HttpClient Dono, long ClinicaId)> ClinicaComProfissionaisAsync(string nome, PlanoCat plano, int profissionais)
    {
        var c = await Semente.ClinicaAsync(nome);
        var dono = await api.ComoAsync(c.Dono.Email);
        while (Ativos(c.Id) < profissionais)
            (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Prof " + Guid.NewGuid().ToString("N")[..6] })).EnsureSuccessStatusCode();
        (await Operador(HttpMethod.Put, $"/api/admin/operador/clinicas/{c.Id}/plano", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        (await dono.PutAsJsonAsync("/api/plano/documento-cobranca", new { documento = "529.982.247-25" })).EnsureSuccessStatusCode();
        return (dono, c.Id);
    }

    private static int Ativos(long clinicaId)
    {
        using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinicaId });
        return db.Profissionais.Count(p => p.Ativo);
    }

    private static async Task<AssinaturaClinica> AssinaturaAsync(long clinicaId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        return await db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking().SingleAsync(a => a.ClinicaId == clinicaId);
    }

    [Fact]
    public async Task ANUAL_EM_12X_PAGA_MES_A_MES_E_CANCELAR_COBRA_SO_O_DESCONTO_DOS_MESES_USADOS()
    {
        var plano = await PlanoAnualAsync(incluidos: 5);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlAnual12", plano, 1);
        var primeira = (await (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_12x" })).Content.ReadFromJsonAsync<Cob>())!;
        Assert.Equal(21200, primeira.ValorCentavos);
        var a = await AssinaturaAsync(clinica);
        Assert.Equal(Periodicidade.AnualParcelado, a.Periodicidade);
        var sub = a.AssinaturaNoGateway!;

        string Pagamento(int i) => i == 1 ? $"pay_{sub}_1" : $"pay_{sub}_{i}_{clinica}";
        for (var i = 1; i <= 3; i++)
        {
            if (i > 1) Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", Pagamento(i), sub, 212m)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", Pagamento(i), sub, 212m)).StatusCode);
        }
        a = await AssinaturaAsync(clinica);
        Assert.Equal(1, a.Ciclo);
        Assert.InRange(a.PagoAte!.Value, a.CicloInicio!.Value.AddMonths(3).AddMinutes(-1), a.CicloInicio!.Value.AddMonths(3).AddMinutes(1));

        // Simular não muda nada; o acerto é o desconto dos 3 meses usados: 3 × (249 − 212).
        var sim = (await dono.GetFromJsonAsync<Cancelamento>("/api/plano/cancelamento"))!;
        Assert.Equal(("anual_12x", 3, 3 * 24900, 3 * 21200, 3 * 3700, 0, false),
            (sim.Periodicidade, sim.MesesUsados, sim.ValorCheioCentavos, sim.ValorPagoCentavos, sim.CobrarCentavos, sim.DevolverCentavos, sim.Cancelado));
        Assert.NotNull((await AssinaturaAsync(clinica)).AssinaturaNoGateway);

        var feito = (await (await dono.PostAsync("/api/plano/cancelamento", null)).Content.ReadFromJsonAsync<Cancelamento>())!;
        Assert.True(feito.Cancelado);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        Assert.Contains(sub, gw.Canceladas);
        var acerto = gw.Avulsas.Single(x => x.IdCliente == a.ClienteNoGateway);
        Assert.Equal(3 * 3700, acerto.Valor);

        // Sem multa e nada se apaga: usa até o fim do que pagou.
        var tela = (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!;
        Assert.Equal("em_dia", tela.Resumo.Estado);
        Assert.True(tela.Resumo.EnviaAutomatico);
        Assert.Contains(tela.Cobrancas, x => x.Situacao == "pendente" && x.ValorCentavos == 3 * 3700);

        // Repetir o cancelamento não cobra de novo; o acerto pago pelo webhook (avulsa, sem assinatura) fica pago.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsync("/api/plano/cancelamento", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", acerto.IdPagamento, null, 111m)).StatusCode);
        Assert.Contains((await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!.Cobrancas, x => x.Situacao == "paga" && x.ValorCentavos == 11100);
        Assert.Equal(a.PagoAte, (await AssinaturaAsync(clinica)).PagoAte);
        Assert.Equal(SituacaoAssinatura.Cancelada, (await AssinaturaAsync(clinica)).Situacao);
    }

    [Fact]
    public async Task ANUAL_A_VISTA_COBRA_O_ADICIONAL_PROPORCIONAL_E_CANCELAR_DEVOLVE_OS_MESES_NAO_USADOS()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlAnualVista", plano, 1);
        // Mensal não tem; à vista é UMA cobrança anual de 12 parcelas.
        Assert.Equal(HttpStatusCode.BadRequest, (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "trimestral" })).StatusCode);
        var ano = (await (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).Content.ReadFromJsonAsync<Cob>())!;
        Assert.Equal(12 * 21200, ano.ValorCentavos);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        Assert.Contains(clinica, gw.Anuais);
        var a = await AssinaturaAsync(clinica);
        var sub = a.AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 2544m)).StatusCode);
        a = await AssinaturaAsync(clinica);
        Assert.Equal((1, Periodicidade.AnualAVista), (a.Ciclo, a.Periodicidade));
        Assert.InRange(a.PagoAte!.Value, a.CicloInicio!.Value.AddMonths(12).AddMinutes(-1), a.CicloInicio!.Value.AddMonths(12).AddMinutes(1));

        // Entra um profissional adicional no mês 1: paga R$ 25 × 12 meses que faltam, avulso; o próximo ano sobe.
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Adicional Anual" })).EnsureSuccessStatusCode();
        var adicional = gw.Avulsas.Single(x => x.IdCliente == a.ClienteNoGateway);
        Assert.Equal(12 * 2500, adicional.Valor);
        Assert.Contains((sub, 12 * (21200 + 2500)), gw.ValoresAlterados);
        // Sair gera crédito dos meses que faltam (2..12); voltar no mesmo mês usa o crédito: nada novo no gateway.
        var lista = (await dono.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!;
        var novo = lista.Single(p => p.Nome == "Dr. Adicional Anual");
        (await dono.PutAsJsonAsync($"/api/profissionais/{novo.Id}", new { nome = novo.Nome, duracaoPadraoMinutos = novo.DuracaoPadraoMinutos, cor = novo.Cor, ativo = false })).EnsureSuccessStatusCode();
        Assert.Equal(11 * 2500, (await AssinaturaAsync(clinica)).CreditoCentavos);
        (await dono.PutAsJsonAsync($"/api/profissionais/{novo.Id}", new { nome = novo.Nome, duracaoPadraoMinutos = novo.DuracaoPadraoMinutos, cor = novo.Cor, ativo = true })).EnsureSuccessStatusCode();
        Assert.Single(gw.Avulsas, x => x.IdCliente == a.ClienteNoGateway);
        Assert.Equal(0, (await AssinaturaAsync(clinica)).CreditoCentavos);
        // Avulsa com valor errado não vale; com o certo, fica paga sem mexer no período.
        await Webhook("PAYMENT_RECEIVED", adicional.IdPagamento, null, 1m);
        await Webhook("PAYMENT_RECEIVED", adicional.IdPagamento, null, 300m);
        Assert.Equal(a.PagoAte, (await AssinaturaAsync(clinica)).PagoAte);

        // Cancelar no mês 1: usa 1 mês no preço mensal (R$ 249 + R$ 29 do adicional); devolve o resto.
        var esperado = 12 * 21200 + 12 * 2500 - (24900 + 2900);
        var feito = (await (await dono.PostAsync("/api/plano/cancelamento", null)).Content.ReadFromJsonAsync<Cancelamento>())!;
        Assert.Equal((1, esperado, 0), (feito.MesesUsados, feito.DevolverCentavos, feito.CobrarCentavos));
        var estornos = gw.Estornos.Where(e => e.IdPagamento == $"pay_{sub}_1" || e.IdPagamento == adicional.IdPagamento).ToList();
        Assert.Equal(esperado, estornos.Sum(e => e.Valor));
        Assert.Equal(12 * 21200, estornos.Single(e => e.IdPagamento == $"pay_{sub}_1").Valor);   // primeiro a anuidade

        var depois = await AssinaturaAsync(clinica);
        Assert.Equal(SituacaoAssinatura.Cancelada, depois.Situacao);
        Assert.Equal(a.CicloInicio!.Value.AddMonths(1), depois.PagoAte);                         // usa até o fim do mês 1
        var tela = (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!;
        Assert.Equal("em_dia", tela.Resumo.Estado);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinica });
        var acoes = await db.EventosAcesso.Select(e => e.Acao).ToListAsync();
        Assert.Contains(AcoesTrilha.PlanoCancelado, acoes);
        Assert.Contains(AcoesTrilha.CobrancaEstornada, acoes);
    }

    private sealed record TelaAnual(Resumo Resumo, string? Aviso, string Periodicidade, long PlanoId, string? CicloFim,
        bool RenovacaoCancelada, string? TrocaParaMensalEm, int CreditoCentavos, string? ProximaPeriodicidade = null,
        string? TrocaDePeriodicidadeEm = null, int? ProximoValorCentavos = null, string? PlanoAgendado = null,
        string? PlanoAgendadoEm = null, int? PlanoAgendadoValorCentavos = null);
    private sealed record Downgrade(long Id, string Nome, int ValorCentavos, string Forma, string ValeEm, bool Cabe, string? Motivo);

    private static DateOnly DiaUtc(DateTime utc) => DateOnly.FromDateTime(utc);

    [Fact]
    public async Task PASSAR_PARA_O_MENSAL_LEVA_O_CREDITO_PARA_AS_MENSALIDADES_E_CANCELAR_DEVOLVE_O_RESTO()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlCreditoMensal", plano, 2);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 12 * (212m + 25m))).StatusCode);
        var sai = (await dono.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!.First(p => p.Ativo);
        (await dono.PutAsJsonAsync($"/api/profissionais/{sai.Id}", new { nome = sai.Nome, duracaoPadraoMinutos = sai.DuracaoPadraoMinutos, cor = sai.Cor, ativo = false })).EnsureSuccessStatusCode();
        Assert.Equal(11 * 2500, (await AssinaturaAsync(clinica)).CreditoCentavos);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();

        // Passa para o mensal: o crédito NÃO volta em dinheiro; abate a primeira mensalidade até o mínimo do gateway.
        (await dono.PutAsJsonAsync("/api/plano/periodicidade", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        Assert.DoesNotContain(gw.Estornos, e => e.IdPagamento == $"pay_{sub}_1");
        var a = await AssinaturaAsync(clinica);
        var proxima = a.ProximaAssinaturaNoGateway!;
        Assert.Contains(($"pay_{proxima}_1", 500), gw.ValoresDePagamento);
        Assert.Equal(27500 - 24400, a.CreditoCentavos);
        // A segunda mensalidade leva o resto do crédito.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{proxima}_1", proxima, 5m)).StatusCode);
        Assert.Equal((proxima, Periodicidade.Mensal), ((await AssinaturaAsync(clinica)).AssinaturaNoGateway, (await AssinaturaAsync(clinica)).Periodicidade));
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", $"pay_{proxima}_2", proxima, 249m)).StatusCode);
        Assert.Contains(($"pay_{proxima}_2", 24900 - 3100), gw.ValoresDePagamento);
        Assert.Equal(0, (await AssinaturaAsync(clinica)).CreditoCentavos);

        // Cancelar com a mensalidade em aberto: o crédito dela volta e é devolvido (estorno na anuidade).
        (await dono.PostAsync("/api/plano/cancelamento", null)).EnsureSuccessStatusCode();
        Assert.Contains(($"pay_{sub}_1", 3100), gw.Estornos);
        Assert.Equal(0, (await AssinaturaAsync(clinica)).CreditoCentavos);
    }

    [Fact]
    public async Task NAO_RENOVAR_DEVOLVE_O_CREDITO()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlCreditoNaoRenova", plano, 2);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 12 * (212m + 25m))).StatusCode);
        var sai = (await dono.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!.First(p => p.Ativo);
        (await dono.PutAsJsonAsync($"/api/profissionais/{sai.Id}", new { nome = sai.Nome, duracaoPadraoMinutos = sai.DuracaoPadraoMinutos, cor = sai.Cor, ativo = false })).EnsureSuccessStatusCode();
        (await dono.DeleteAsync("/api/plano/renovacao")).EnsureSuccessStatusCode();
        Assert.Contains(($"pay_{sub}_1", 11 * 2500), api.Services.GetRequiredService<GatewayDeTeste>().Estornos);
        Assert.Equal(0, (await AssinaturaAsync(clinica)).CreditoCentavos);
    }

    [Fact]
    public async Task AVISO_DE_RENOVACAO_MOSTRA_O_VALOR_E_DIZ_QUANDO_MUDOU()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlAvisoValor", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 2544m)).StatusCode);
        await VoltarCicloAsync(clinica, DateTime.UtcNow.AddMonths(-12).AddDays(20));
        var aviso = (await dono.GetFromJsonAsync<TelaAnual>("/api/plano"))!.Aviso!;
        Assert.Matches(@"por R\$\s2\.544,00 à vista\.", aviso);
        Assert.DoesNotContain("mudou", aviso);

        // Entra um adicional: a renovação sobe, e o aviso diz de quanto para quanto e por quê.
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Novo Adicional" })).EnsureSuccessStatusCode();
        aviso = (await dono.GetFromJsonAsync<TelaAnual>("/api/plano"))!.Aviso!;
        Assert.Matches(@"por R\$\s2\.844,00 à vista\. O valor mudou: no ano atual foi R\$\s2\.544,00 \(mudou o número de profissionais adicionais\)", aviso);
    }

    [Fact]
    public async Task DOWNGRADE_AGENDADO_VALE_NO_FIM_DO_PERIODO_PODE_SER_DESFEITO_E_RESPEITA_O_TETO()
    {
        var menor = await PlanoComAnualAsync(14900, 12700, incluidos: 2);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{menor.Id}", new
        {
            codigo = menor.Codigo, nome = menor.Nome, gratuito = false, precoMensalCentavos = 14900, whatsappOficial = false,
            limiteConexoes = 1, ativo = true, limiteProfissionais = 2, precoAnualParcelaCentavos = 12700
        })).EnsureSuccessStatusCode();
        var maior = await PlanoComAnualAsync(24900, 21200, incluidos: 5);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlDowngrade", maior, 2);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 249m)).StatusCode);
        var pagoAte = (await AssinaturaAsync(clinica)).PagoAte!.Value;
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();

        // O dono vê o preço novo e a data antes de confirmar.
        var op = (await dono.GetFromJsonAsync<List<Downgrade>>("/api/plano/downgrades"))!.Single(o => o.Id == menor.Id);
        Assert.Equal((14900, "mensal", true), (op.ValorCentavos, op.Forma, op.Cabe));
        var t = (await (await dono.PutAsJsonAsync("/api/plano/troca", new { planoId = menor.Id })).Content.ReadFromJsonAsync<TelaAnual>())!;
        Assert.Equal((maior.Id, menor.Nome, 14900, op.ValeEm), (t.PlanoId, t.PlanoAgendado, t.PlanoAgendadoValorCentavos, t.PlanoAgendadoEm));
        Assert.Contains("passa a ser", t.Aviso);
        Assert.DoesNotContain(gw.ValoresAlterados, v => v.IdAssinatura == sub);   // nada muda antes da data
        // Com o menor agendado, não passa do teto dele.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Terceiro" })).StatusCode);

        // Desfazer libera de novo; com 3 ativos o menor não cabe, e o motivo aparece.
        (await dono.DeleteAsync("/api/plano/troca")).EnsureSuccessStatusCode();
        Assert.Null((await AssinaturaAsync(clinica)).PlanoAgendadoId);
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dr. Terceiro" })).EnsureSuccessStatusCode();
        op = (await dono.GetFromJsonAsync<List<Downgrade>>("/api/plano/downgrades"))!.Single(o => o.Id == menor.Id);
        Assert.False(op.Cabe);
        Assert.Contains("hoje são 3", op.Motivo);
        var recusa = await dono.PutAsJsonAsync("/api/plano/troca", new { planoId = menor.Id });
        Assert.Equal(HttpStatusCode.Conflict, recusa.StatusCode);
        Assert.Contains("Desative profissionais", (await recusa.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        // Volta a 2 ativos, agenda; a cobrança do mês seguinte já nasce no menor.
        var terceiro = (await dono.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!.Single(p => p.Nome == "Dr. Terceiro");
        (await dono.PutAsJsonAsync($"/api/profissionais/{terceiro.Id}", new { nome = terceiro.Nome, duracaoPadraoMinutos = terceiro.DuracaoPadraoMinutos, cor = terceiro.Cor, ativo = false })).EnsureSuccessStatusCode();
        (await dono.PutAsJsonAsync("/api/plano/troca", new { planoId = menor.Id })).EnsureSuccessStatusCode();
        // Cobrança gerada antes do fim do mês pago (do mês em curso) não muda.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", $"pay_{sub}_x", sub, 249m, vencimento: DiaUtc(pagoAte).AddDays(-10))).StatusCode);
        Assert.Equal(maior.Id, (await AssinaturaAsync(clinica)).PlanoId);
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", $"pay_{sub}_2", sub, 249m, vencimento: DiaUtc(pagoAte))).StatusCode);
        var a = await AssinaturaAsync(clinica);
        Assert.Equal((menor.Id, (long?)null, 14900), (a.PlanoId, a.PlanoAgendadoId, a.ValorContratadoCentavos));
        Assert.Contains((sub, 14900), gw.ValoresAlterados);
        Assert.Contains(($"pay_{sub}_2", 14900), gw.ValoresDePagamento);
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_2", sub, 149m, vencimento: DiaUtc(pagoAte))).StatusCode);
        Assert.True((await AssinaturaAsync(clinica)).PagoAte > pagoAte);
    }

    [Fact]
    public async Task MENSAL_PASSA_PARA_O_ANUAL_NO_PROXIMO_VENCIMENTO_SEM_PROPORCIONAL()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlParaAnual", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 249m)).StatusCode);
        var pagoAte = (await AssinaturaAsync(clinica)).PagoAte!.Value;
        // O gateway já gerou a mensalidade seguinte; ela sai quando o anual assume.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", $"pay_{sub}_2", sub, 249m, vencimento: DiaUtc(pagoAte))).StatusCode);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();

        var t = (await (await dono.PutAsJsonAsync("/api/plano/periodicidade", new { periodicidade = "anual_a_vista" })).Content.ReadFromJsonAsync<TelaAnual>())!;
        Assert.Equal(("mensal", "anual_a_vista", 12 * 21200), (t.Periodicidade, t.ProximaPeriodicidade, t.ProximoValorCentavos));
        Assert.Contains("passa para o anual à vista", t.Aviso);
        Assert.Contains(clinica, gw.Anuais);
        Assert.Contains($"pay_{sub}_2", gw.PagamentosRemovidos);
        Assert.Single(gw.Fins, f => f.IdAssinatura == sub);
        Assert.DoesNotContain(gw.Avulsas, x => x.IdCliente == $"cus_{clinica}");   // sem cobrança proporcional
        var proxima = (await AssinaturaAsync(clinica)).ProximaAssinaturaNoGateway!;

        // Paga a anuidade: vira anual à vista, o ano começa no fim do mês que já estava pago.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{proxima}_1", proxima, 2544m)).StatusCode);
        var a = await AssinaturaAsync(clinica);
        Assert.Equal((proxima, Periodicidade.AnualAVista, 1, (string?)null), (a.AssinaturaNoGateway, a.Periodicidade, a.Ciclo, a.ProximaAssinaturaNoGateway));
        Assert.Equal(pagoAte, a.CicloInicio);
        Assert.Equal(pagoAte.AddMonths(12), a.PagoAte);
    }


    /// <summary>Plano pago com mensal, anual 12x e adicional configuráveis.</summary>
    private async Task<PlanoCat> PlanoComAnualAsync(int mensal, int parcela, int incluidos = 5)
    {
        var plano = await PlanoPagoAsync(mensal);
        (await Operador(HttpMethod.Put, $"/api/admin/operador/planos/{plano.Id}", new
        {
            codigo = plano.Codigo, nome = plano.Nome, gratuito = false, precoMensalCentavos = mensal, whatsappOficial = true,
            limiteConexoes = 3, ativo = true, profissionaisIncluidos = incluidos, precoProfissionalAdicionalCentavos = 2900,
            precoAnualParcelaCentavos = parcela, precoAnualProfissionalAdicionalCentavos = 2500
        })).EnsureSuccessStatusCode();
        return plano;
    }

    private sealed record Desc(int Percentual, int Total, int Restantes, string Motivo, string Texto);
    private sealed record DetalheDesc(Desc? Desconto);
    private sealed record CobDesc(long Id, int ValorCentavos, string Situacao, int DescontoCentavos);
    private sealed record TelaDesc(string? Desconto, List<CobDesc> Cobrancas, int CreditoCentavos);
    private sealed record Simulacao(long Id, string Nome, int ValorMensalCentavos);
    private sealed record PreviaDesc(List<string> Linhas, List<Simulacao> Planos, long? PlanoSimuladoId);

    private Task<HttpResponseMessage> DarDescontoAsync(long clinica, int percentual, int cobrancas, string? motivo = "Fundador", string fim = "") =>
        Operador(HttpMethod.Post, $"/api/admin/operador/clinicas/{clinica}/desconto{fim}", new { percentual, cobrancas, motivo });
    private async Task<Desc?> DescontoAsync(long clinica) =>
        (await (await Operador(HttpMethod.Get, $"/api/admin/operador/clinicas/{clinica}")).Content.ReadFromJsonAsync<DetalheDesc>())!.Desconto;

    [Fact]
    public async Task DESCONTO_DO_OPERADOR_VALE_NAS_COBRANCAS_COMBINADAS_E_DEPOIS_VOLTA_AO_CHEIO()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlDesc", plano, 1);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;

        // Recusas: sem motivo, fora da faixa, clínica inexistente, sem chave.
        Assert.Equal(HttpStatusCode.BadRequest, (await DarDescontoAsync(clinica, 20, 2, " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DarDescontoAsync(clinica, 91, 2)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DarDescontoAsync(clinica, 20, 25)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DarDescontoAsync(999999, 20, 2)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await dono.PostAsJsonAsync($"/api/admin/operador/clinicas/{clinica}/desconto", new { percentual = 20, cobrancas = 2, motivo = "eu mesmo" })).StatusCode);

        // A prévia diz os valores e não grava.
        var previa = (await (await DarDescontoAsync(clinica, 20, 2, fim: "/previa")).Content.ReadFromJsonAsync<PreviaDesc>())!;
        Assert.Contains("199,20", previa.Linhas[0]);
        Assert.Contains(previa.Linhas, l => l.Contains("já passa a") && l.Contains("199,20"));
        Assert.Null(await DescontoAsync(clinica));

        // A cobrança em aberto já é a primeira das duas.
        (await DarDescontoAsync(clinica, 20, 2)).EnsureSuccessStatusCode();
        Assert.Contains(($"pay_{sub}_1", 19920), gw.ValoresDePagamento);
        Assert.Equal((20, 2, 1), ((await DescontoAsync(clinica))!.Percentual, (await DescontoAsync(clinica))!.Total, (await DescontoAsync(clinica))!.Restantes));
        Assert.Equal(HttpStatusCode.Conflict, (await DarDescontoAsync(clinica, 50, 1)).StatusCode);   // um de cada vez
        var tela = (await dono.GetFromJsonAsync<TelaDesc>("/api/plano"))!;
        Assert.Contains("na próxima cobrança", tela.Desconto);
        Assert.DoesNotContain("Fundador", await dono.GetStringAsync("/api/plano"));                     // o motivo é do operador
        Assert.Equal((19920, 4980), (tela.Cobrancas[0].ValorCentavos, tela.Cobrancas[0].DescontoCentavos));

        // O valor cheio não libera; o da cobrança, sim.
        await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 249m);
        Assert.Null((await AssinaturaAsync(clinica)).PagoAte);
        await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 199.20m);
        Assert.NotNull((await AssinaturaAsync(clinica)).PagoAte);

        // A segunda nasce cheia no gateway e recebe o desconto (o aviso repetido não gasta outro).
        await Webhook("PAYMENT_CREATED", $"pay_{sub}_2", sub, 249m);
        await Webhook("PAYMENT_CREATED", $"pay_{sub}_2", sub, 249m);
        Assert.Contains(($"pay_{sub}_2", 19920), gw.ValoresDePagamento);
        Assert.Null(await DescontoAsync(clinica));

        // Entrou um profissional adicional: a cobrança em aberto sobe e o desconto acompanha (278 − 20%).
        (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Desconto" })).EnsureSuccessStatusCode();
        Assert.Contains(($"pay_{sub}_2", 22240), gw.ValoresDePagamento);
        var pago = (await AssinaturaAsync(clinica)).PagoAte;
        await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_2", sub, 222.40m);
        Assert.True((await AssinaturaAsync(clinica)).PagoAte > pago);

        // Acabou: a terceira é cheia, e o operador pode dar outro.
        await Webhook("PAYMENT_CREATED", $"pay_{sub}_3", sub, 278m);
        Assert.DoesNotContain(gw.ValoresDePagamento, v => v.IdPagamento == $"pay_{sub}_3");
        pago = (await AssinaturaAsync(clinica)).PagoAte;
        await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_3", sub, 278m);
        Assert.True((await AssinaturaAsync(clinica)).PagoAte > pago);
        (await DarDescontoAsync(clinica, 10, 5)).EnsureSuccessStatusCode();
        Assert.Equal(5, (await DescontoAsync(clinica))!.Restantes);

        // Encerrar: a próxima já é cheia.
        Assert.Equal(HttpStatusCode.NoContent, (await Operador(HttpMethod.Delete, $"/api/admin/operador/clinicas/{clinica}/desconto")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Operador(HttpMethod.Delete, $"/api/admin/operador/clinicas/{clinica}/desconto")).StatusCode);
        await Webhook("PAYMENT_CREATED", $"pay_{sub}_4", sub, 278m);
        Assert.DoesNotContain(gw.ValoresDePagamento, v => v.IdPagamento == $"pay_{sub}_4");
    }

    private sealed record EvDesc(string Acao, string? Detalhe);
    private sealed record DetalheHist(List<EvDesc> UltimosEventosDoOperador);

    [Fact]
    public async Task CLINICA_NO_PILOTO_SIMULA_O_DESCONTO_EM_REAIS_SEM_GRAVAR_E_O_HISTORICO_E_LEGIVEL()
    {
        var c = await Semente.ClinicaAsync("PlSimula");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.Profissionais.IgnoreQueryFilters().Where(p => p.ClinicaId == c.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Ativo, false));
        var plano = await PlanoAnualAsync(incluidos: 5);
        async Task<PreviaDesc> Previa(long? simular) => (await (await Operador(HttpMethod.Post, $"/api/admin/operador/clinicas/{c.Id}/desconto/previa",
            new { percentual = 20, cobrancas = 3, motivo = "teste", planoParaSimular = simular })).Content.ReadFromJsonAsync<PreviaDesc>())!;

        // Sem pedido: já vem com um plano e deixa escolher outro.
        var p = await Previa(null);
        Assert.Contains(p.Planos, x => x.Id == p.PlanoSimuladoId);
        p = await Previa(plano.Id);
        Assert.Contains(p.Linhas, l => l.StartsWith("Simulação") && l.Contains("249,00") && l.Contains("199,20"));
        Assert.Contains(p.Linhas, l => l.Contains("o dono não conta"));
        Assert.Equal(HttpStatusCode.NotFound, (await Operador(HttpMethod.Post, $"/api/admin/operador/clinicas/{c.Id}/desconto/previa",
            new { percentual = 20, cobrancas = 3, motivo = "teste", planoParaSimular = 999999 })).StatusCode);

        // Com pedido pendente, a conta é pelo plano pedido, sem seletor.
        var dono = await api.ComoAsync(c.Dono.Email);
        (await dono.PostAsJsonAsync("/api/plano/pedido", new { planoId = plano.Id })).EnsureSuccessStatusCode();
        p = await Previa(null);
        Assert.Empty(p.Planos);
        Assert.Contains(p.Linhas, l => l.StartsWith("Pelo pedido pendente") && l.Contains("199,20"));
        Assert.Null(await DescontoAsync(c.Id));
        Assert.Equal("piloto", (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!.Resumo.Codigo);

        (await DarDescontoAsync(c.Id, 20, 3)).EnsureSuccessStatusCode();
        Assert.Contains("199,20", (await DescontoAsync(c.Id))!.Texto);
        var h = (await (await Operador(HttpMethod.Get, $"/api/admin/operador/clinicas/{c.Id}")).Content.ReadFromJsonAsync<DetalheHist>())!;
        Assert.Equal("20% em 3 cobranças", h.UltimosEventosDoOperador.First(e => e.Acao == "desconto_concedido").Detalhe);
    }

    [Theory]
    [InlineData("clinica_criada", "clinica:exemplo-pedido", null)]
    [InlineData("desconto_encerrado", "percentual:20;restavam:1", "era de 20%, faltava 1 cobrança")]
    [InlineData("plano_alterado", "plano:1->clinica", "de Piloto para Clínica")]
    [InlineData("plano_alterado", "plano:1->piloto;ate:2026-12-26", "Piloto, até 26/12/2026")]
    [InlineData("plano_alterado", "plano:1->3;downgrade_agendado;valor:100;pagamento:pay_x", "de Piloto para Clínica")]
    [InlineData("limite_conexoes_alterado", "limite_conexoes:3->5;motivo:pediu; duas unidades: sul", "de 3 para 5 números, motivo: pediu; duas unidades: sul")]
    [InlineData("limite_conexoes_alterado", "limite_conexoes:5->1;do_plano", "voltou ao limite do plano, 1 número")]
    [InlineData("convite_reenviado_operador", "usuario:7", "para Ana")]
    [InlineData("clinica_bloqueada", "motivo:Sem pagamento", "motivo: Sem pagamento")]
    [InlineData("pedido_plano_recusado", "pedido:4;motivo:Ligamos amanhã", "motivo: Ligamos amanhã")]
    [InlineData("desconto_concedido", "formato novo", null)]
    public void HISTORICO_DO_OPERADOR_NAO_MOSTRA_CODIGO(string acao, string alvo, string? esperado) =>
        Assert.Equal(esperado, CareIn.Infra.Servicos.HistoricoDoOperador.Detalhe(acao, alvo,
            new Dictionary<string, string> { ["1"] = "Piloto", ["piloto"] = "Piloto", ["3"] = "Clínica", ["clinica"] = "Clínica" },
            new Dictionary<long, string> { [7] = "Ana" }));

    [Fact]
    public async Task DESCONTO_DE_POUCAS_COBRANCAS_NAO_VIRA_UM_ANO_INTEIRO_NO_A_VISTA_E_VOLTA_SE_A_COBRANCA_SAI()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlDescAno", plano, 1);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        // Dado antes de assinar: fica guardado e entra na primeira cobrança.
        (await DarDescontoAsync(clinica, 50, 4)).EnsureSuccessStatusCode();
        Assert.Contains("nas 4 primeiras cobranças", (await dono.GetFromJsonAsync<TelaDesc>("/api/plano"))!.Desconto);
        var primeira = (await (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).Content.ReadFromJsonAsync<CobDesc>())!;
        Assert.Equal((12450, 12450), (primeira.ValorCentavos, primeira.DescontoCentavos));
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 124.50m);
        var pagoAte = (await AssinaturaAsync(clinica)).PagoAte!.Value;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == clinica).ExecuteUpdateAsync(s => s.SetProperty(a => a.CreditoCentavos, 1000));
        await Webhook("PAYMENT_CREATED", $"pay_{sub}_2", sub, 249m, vencimento: DiaUtc(pagoAte));
        Assert.Contains(($"pay_{sub}_2", 11450), gw.ValoresDePagamento);   // primeiro o desconto, depois o crédito
        Assert.Equal(2, (await DescontoAsync(clinica))!.Restantes);

        // Passa para o anual à vista: a mensalidade em aberto sai e devolve o desconto e o crédito. Restam 3
        // cobranças, que cobrem 3 dos 12 meses: 2.544 − 50% de 636 − 10 de crédito.
        (await dono.PutAsJsonAsync("/api/plano/periodicidade", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var proxima = (await AssinaturaAsync(clinica)).ProximaAssinaturaNoGateway!;
        Assert.Contains(($"pay_{proxima}_1", 254400 - 31800 - 1000), gw.ValoresDePagamento);
        Assert.Null(await DescontoAsync(clinica));
        Assert.Equal(0, (await AssinaturaAsync(clinica)).CreditoCentavos);
        await Webhook("PAYMENT_RECEIVED", $"pay_{proxima}_1", proxima, 2216m);
        Assert.Equal((1, Periodicidade.AnualAVista), ((await AssinaturaAsync(clinica)).Ciclo, (await AssinaturaAsync(clinica)).Periodicidade));
    }

    /// <summary>Leva o início do ciclo para trás, como se o ano tivesse começado há tanto tempo.</summary>
    private static async Task VoltarCicloAsync(long clinicaId, DateTime inicio)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var a = await db.AssinaturasClinica.IgnoreQueryFilters().SingleAsync(x => x.ClinicaId == clinicaId);
        a.CicloInicio = inicio;
        a.PagoAte = inicio.AddMonths(12);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ANUAL_RENOVA_SOZINHO_COM_AVISO_DE_30_E_7_DIAS_E_A_CLINICA_PODE_NAO_RENOVAR()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlRenova", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 2544m)).StatusCode);
        async Task<TelaAnual> Tela() => (await dono.GetFromJsonAsync<TelaAnual>("/api/plano"))!;

        // Longe do fim: sem aviso.
        Assert.Null((await Tela()).Aviso);
        // 20 dias antes: avisa que renova sozinho por mais 12 meses.
        await VoltarCicloAsync(clinica, DateTime.UtcNow.AddMonths(-12).AddDays(20));
        var t = await Tela();
        Assert.Contains("renova sozinho por mais 12 meses", t.Aviso);
        Assert.DoesNotContain("Faltam", t.Aviso);
        Assert.True(t.Resumo.Avisar);
        // 5 dias antes: o aviso da última semana.
        await VoltarCicloAsync(clinica, DateTime.UtcNow.AddMonths(-12).AddDays(5));
        Assert.StartsWith("Faltam 5 dia(s)", (await Tela()).Aviso);

        // Não renovar: o Asaas recebe a data final; o ano pago continua valendo.
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        var r = await dono.DeleteAsync("/api/plano/renovacao");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        t = (await r.Content.ReadFromJsonAsync<TelaAnual>())!;
        Assert.True(t.RenovacaoCancelada);
        Assert.Contains("não será renovado", t.Aviso);
        Assert.Equal("em_dia", t.Resumo.Estado);
        Assert.Single(gw.Fins, f => f.IdAssinatura == sub);
        Assert.DoesNotContain(sub, gw.Canceladas);
        // Repetir não faz nada de novo.
        (await dono.DeleteAsync("/api/plano/renovacao")).EnsureSuccessStatusCode();
        Assert.Single(gw.Fins, f => f.IdAssinatura == sub);

        // Passado o ano, sem renovação: plano encerrado (só o envio automático para; nada se apaga).
        await VoltarCicloAsync(clinica, DateTime.UtcNow.AddMonths(-12).AddDays(-1));
        t = await Tela();
        Assert.Equal("cancelado", t.Resumo.Estado);
        Assert.False(t.Resumo.EnviaAutomatico);
    }

    [Fact]
    public async Task CREDITO_DE_QUEM_SAIU_ABATE_NA_RENOVACAO_DO_A_VISTA()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlCredito", plano, 2);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 12 * (212m + 25m))).StatusCode);

        // O adicional sai no mês 1: crédito dos 11 meses seguintes, e o próximo ano cai para só a base.
        var lista = (await dono.GetFromJsonAsync<List<Prof>>("/api/profissionais"))!;
        var sai = lista.First(p => p.Ativo);
        (await dono.PutAsJsonAsync($"/api/profissionais/{sai.Id}", new { nome = sai.Nome, duracaoPadraoMinutos = sai.DuracaoPadraoMinutos, cor = sai.Cor, ativo = false })).EnsureSuccessStatusCode();
        Assert.Equal(11 * 2500, (await dono.GetFromJsonAsync<TelaAnual>("/api/plano"))!.CreditoCentavos);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        Assert.Contains((sub, 12 * 21200), gw.ValoresAlterados);
        Assert.DoesNotContain(gw.Estornos, e => e.IdPagamento == $"pay_{sub}_1");

        // Renovação: o Asaas gera a anuidade nova; o crédito abate o valor dela.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", $"pay_{sub}_2", sub, 12 * 212m)).StatusCode);
        Assert.Contains(($"pay_{sub}_2", 12 * 21200 - 11 * 2500), gw.ValoresDePagamento);
        Assert.Equal(0, (await AssinaturaAsync(clinica)).CreditoCentavos);
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_2", sub, (12 * 21200 - 11 * 2500) / 100m)).StatusCode);
        Assert.Equal(2, (await AssinaturaAsync(clinica)).Ciclo);
    }

    [Fact]
    public async Task NAO_RENOVAR_SO_EXISTE_NO_ANUAL()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, _) = await ClinicaComProfissionaisAsync("PlRenovaMensal", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "mensal" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await dono.DeleteAsync("/api/plano/renovacao")).StatusCode);
        // Do mensal para o anual não é por aqui.
        Assert.Equal(HttpStatusCode.Conflict, (await dono.PutAsJsonAsync("/api/plano/periodicidade", new { periodicidade = "anual_12x" })).StatusCode);
    }

    [Fact]
    public async Task ANUAL_PASSA_PARA_O_MENSAL_SO_NO_FIM_DO_CICLO()
    {
        var plano = await PlanoAnualAsync(incluidos: 1);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlParaMensal", plano, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_12x" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 212m)).StatusCode);
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();

        var r = await dono.PutAsJsonAsync("/api/plano/periodicidade", new { periodicidade = "mensal" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var t = (await r.Content.ReadFromJsonAsync<TelaAnual>())!;
        // Continua no anual até o fim do ano; o mensal já está agendado para o dia seguinte.
        Assert.Equal("anual_12x", t.Periodicidade);
        Assert.NotNull(t.TrocaParaMensalEm);
        Assert.Equal(DateOnly.Parse(t.CicloFim!).AddDays(1), DateOnly.Parse(t.TrocaParaMensalEm!));
        Assert.Single(gw.Fins, f => f.IdAssinatura == sub);
        Assert.Contains(gw.Assinaturas, x => x.ClinicaId == clinica && x.Valor == 24900);
        var a = await AssinaturaAsync(clinica);
        var proxima = a.ProximaAssinaturaNoGateway!;
        Assert.Equal((sub, Periodicidade.AnualParcelado), (a.AssinaturaNoGateway, a.Periodicidade));

        // A primeira mensalidade paga do mensal promove a assinatura nova.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_CREATED", $"pay_{proxima}_1", proxima, 249m)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{proxima}_1", proxima, 249m)).StatusCode);
        a = await AssinaturaAsync(clinica);
        Assert.Equal((proxima, Periodicidade.Mensal, (string?)null), (a.AssinaturaNoGateway, a.Periodicidade, a.ProximaAssinaturaNoGateway));
        Assert.Equal(24900, a.ValorContratadoCentavos);
    }

    private sealed record Upgrade(long Id, string Nome, int PorMesCentavos, int DiferencaMesCentavos, int Meses, int DiferencaCentavos);

    [Fact]
    public async Task UPGRADE_VALE_NA_HORA_COM_A_DIFERENCA_PROPORCIONAL_E_DOWNGRADE_SO_NO_FIM()
    {
        var menor = await PlanoComAnualAsync(14900, 12700, incluidos: 2);
        var maior = await PlanoComAnualAsync(24900, 21200, incluidos: 5);
        var (dono, clinica) = await ClinicaComProfissionaisAsync("PlUpgrade", menor, 1);
        (await dono.PostAsJsonAsync("/api/plano/assinatura", new { periodicidade = "anual_a_vista" })).EnsureSuccessStatusCode();
        var sub = (await AssinaturaAsync(clinica)).AssinaturaNoGateway!;
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", $"pay_{sub}_1", sub, 1524m)).StatusCode);
        // Ano começado há 4 meses e alguns dias: estamos no mês 5, que conta inteiro; faltam 8 meses.
        await VoltarCicloAsync(clinica, DateTime.UtcNow.AddMonths(-4).AddDays(-3));
        var gw = api.Services.GetRequiredService<GatewayDeTeste>();
        var cliente = (await AssinaturaAsync(clinica)).ClienteNoGateway;

        // A lista de upgrade mostra o maior com a diferença de hoje (e não mostra o atual).
        var opcoes = (await dono.GetFromJsonAsync<List<Upgrade>>("/api/plano/upgrades"))!;
        var op = opcoes.Single(o => o.Id == maior.Id);
        Assert.Equal((21200, 8500, 8, 8 * 8500), (op.PorMesCentavos, op.DiferencaMesCentavos, op.Meses, op.DiferencaCentavos));
        Assert.DoesNotContain(opcoes, o => o.Id == menor.Id);

        var r = await dono.PutAsJsonAsync("/api/plano/troca", new { planoId = maior.Id });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(maior.Id, (await r.Content.ReadFromJsonAsync<TelaAnual>())!.PlanoId);
        var dif = gw.Avulsas.Single(x => x.IdCliente == cliente);
        Assert.Equal(8 * (21200 - 12700), dif.Valor);
        Assert.Contains((sub, 12 * 21200), gw.ValoresAlterados);
        var a = await AssinaturaAsync(clinica);
        Assert.Equal((maior.Id, sub), (a.PlanoId, a.AssinaturaNoGateway));
        // A diferença paga (avulsa criada por nós) fica paga sem mexer no período.
        Assert.Equal(HttpStatusCode.OK, (await Webhook("PAYMENT_RECEIVED", dif.IdPagamento, null, 680m)).StatusCode);
        Assert.Equal(a.PagoAte, (await AssinaturaAsync(clinica)).PagoAte);

        // Voltar para o menor não vale agora: fica agendado para o fim do ano pago (teste próprio abaixo).
        var volta = await dono.PutAsJsonAsync("/api/plano/troca", new { planoId = menor.Id });
        Assert.Equal(HttpStatusCode.OK, volta.StatusCode);
        Assert.Equal((maior.Id, menor.Id), ((await AssinaturaAsync(clinica)).PlanoId, (await AssinaturaAsync(clinica)).PlanoAgendadoId));
        Assert.Single(gw.Avulsas, x => x.IdCliente == cliente);
        Assert.Equal(HttpStatusCode.NotFound, (await dono.PutAsJsonAsync("/api/plano/troca", new { planoId = 999999999L })).StatusCode);
        Assert.DoesNotContain((await dono.GetFromJsonAsync<List<Upgrade>>("/api/plano/upgrades"))!, o => o.Id == menor.Id || o.Id == maior.Id);
    }

    [Fact]
    public async Task VENCIDO_CONTINUA_ACESSANDO_AGENDA_E_CADASTRO()
    {
        var c = await Semente.ClinicaAsync("PlVencAcesso");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.PilotoAte, DateTime.UtcNow.AddDays(-1)));
        var dono = await api.ComoAsync(c.Dono.Email);
        var tela = (await dono.GetFromJsonAsync<DaClinica>("/api/plano"))!;
        Assert.Equal("piloto_vencido", tela.Resumo.Estado);
        Assert.False(tela.Resumo.EnviaAutomatico);
        Assert.Equal(HttpStatusCode.OK, (await dono.GetAsync("/api/pacientes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await dono.GetAsync("/api/painel/fila-do-dia")).StatusCode);
    }
}

/// <summary>Sem `Cobranca:Ligada`: o webhook "não existe" e nenhuma cobrança nasce.</summary>
public sealed class ApiSemCobranca() : ApiDeTeste(new() { ["Cobranca:Ligada"] = "false" });

[Collection("banco")]
public sealed class CobrancaDesligadaHttpTests(ApiSemCobranca api) : IClassFixture<ApiSemCobranca>
{
    [Fact]
    public async Task COBRANCA_DESLIGADA_NAO_COBRA_E_O_WEBHOOK_NAO_EXISTE()
    {
        var p = new HttpRequestMessage(HttpMethod.Post, "/api/webhook/cobranca") { Content = JsonContent.Create(new { @event = "PAYMENT_RECEIVED" }) };
        p.Headers.Add(TokenWebhookCobranca.Cabecalho, ApiDeTeste.SegredoCobranca);
        Assert.Equal(HttpStatusCode.NotFound, (await api.CreateClient().SendAsync(p)).StatusCode);

        var c = await Semente.ClinicaAsync("PlDesl");
        var dono = await api.ComoAsync(c.Dono.Email);
        var r = await dono.PostAsync("/api/plano/assinatura", null);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }
}

public sealed class VigenciaDoPlanoTests
{
    private static readonly DateTime Agora = new(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ESTADOS_DO_PLANO()
    {
        AssinaturaClinica A(SituacaoAssinatura s, DateTime? piloto = null, DateTime? pago = null) =>
            new() { Situacao = s, PilotoAte = piloto, PagoAte = pago };

        Assert.Equal(EstadoDoPlano.Piloto, VigenciaDoPlano.Estado(A(SituacaoAssinatura.Piloto), Agora));
        Assert.Equal(EstadoDoPlano.Piloto, VigenciaDoPlano.Estado(A(SituacaoAssinatura.Piloto, Agora.AddSeconds(1)), Agora));
        Assert.Equal(EstadoDoPlano.PilotoVencido, VigenciaDoPlano.Estado(A(SituacaoAssinatura.Piloto, Agora), Agora));
        Assert.Equal(EstadoDoPlano.EmDia, VigenciaDoPlano.Estado(A(SituacaoAssinatura.Ativa, pago: Agora.AddDays(1)), Agora));
        Assert.Equal(EstadoDoPlano.EmAtraso, VigenciaDoPlano.Estado(A(SituacaoAssinatura.Ativa, pago: Agora.AddDays(-4)), Agora));
        Assert.Equal(EstadoDoPlano.Vencido, VigenciaDoPlano.Estado(A(SituacaoAssinatura.Ativa, pago: Agora.AddDays(-6)), Agora));
        Assert.Equal(EstadoDoPlano.Vencido, VigenciaDoPlano.Estado(A(SituacaoAssinatura.Ativa), Agora));
        Assert.Equal(EstadoDoPlano.Cancelado, VigenciaDoPlano.Estado(null, Agora));

        Assert.True(VigenciaDoPlano.EnviaAutomatico(EstadoDoPlano.EmAtraso));
        Assert.False(VigenciaDoPlano.EnviaAutomatico(EstadoDoPlano.PilotoVencido));
        Assert.False(VigenciaDoPlano.EnviaAutomatico(EstadoDoPlano.Vencido));
    }

    [Fact]
    public void TOKEN_DO_WEBHOOK_E_DOCUMENTO_FISCAL()
    {
        Assert.True(TokenWebhookCobranca.Confere("token-certo", "token-certo"));
        Assert.False(TokenWebhookCobranca.Confere("token-errado", "token-certo"));
        Assert.False(TokenWebhookCobranca.Confere(null, "token-certo"));
        Assert.False(TokenWebhookCobranca.Confere("x", ""));

        Assert.Equal("11222333000181", DocumentoFiscal.Normalizar("11.222.333/0001-81"));
        Assert.Equal("52998224725", DocumentoFiscal.Normalizar("529.982.247-25"));
        Assert.Null(DocumentoFiscal.Normalizar("11.222.333/0001-82"));
        Assert.Null(DocumentoFiscal.Normalizar("111.111.111-11"));
        Assert.Null(DocumentoFiscal.Normalizar("123"));
        Assert.Equal("11.222.333/0001-81", DocumentoFiscal.Formatar("11222333000181"));
    }
}
