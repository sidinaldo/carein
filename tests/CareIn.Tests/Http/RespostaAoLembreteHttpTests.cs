using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using CareIn.Core.Entidades;
using CareIn.Infra.Evolution;
using CareIn.Infra.Servicos;
using CareIn.Tests.Infra;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CareIn.Tests.Http;

/// <summary>A API com a Evolution de mentira atrás do roteador: o envio "sai" e fica contado.</summary>
public sealed class ApiComWhatsappDeTeste : ApiDeTeste
{
    public EvolutionDeTeste Evolution { get; } = new() { IdsSequenciais = true };

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s => s.AddScoped<ClienteEvolution>(_ => Evolution.Cliente()));
    }

    public async Task<int> RodarLembretesAsync(long clinicaId)
    {
        using var escopo = Services.CreateScope();
        return await escopo.ServiceProvider.GetRequiredService<ProcessadorLembretes>().ProcessarLoteAsync(clinicaId, default);
    }

    public async Task<int> RodarRespostasAsync(long clinicaId)
    {
        using var escopo = Services.CreateScope();
        return await escopo.ServiceProvider.GetRequiredService<ProcessadorRespostas>().ProcessarLoteAsync(clinicaId, default);
    }
}

/// <summary>===================== FASE 3, BLOCO 3: A RESPOSTA NO WHATSAPP =====================
///
/// Ponta a ponta, como o documento da fase pede: marca no portal → recebe o lembrete → responde "1"
/// no WhatsApp → a agenda mostra confirmada, com o canal na trilha. E o resto: cancelar libera a
/// vaga, remarcar manda o link do portal (que vale uma vez), ambíguo fica com a recepção sem robô
/// responder, webhook repetido não age duas vezes.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class RespostaAoLembreteHttpTests(ApiComWhatsappDeTeste api) : IClassFixture<ApiComWhatsappDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Consulta(long Id, string Estado, string Inicio);
    private sealed record Evento(string? De, string Para, string? Motivo, string? UsuarioNome, string Quando, string Canal);
    private sealed record Detalhe(Consulta Consulta, List<Evento> Historico);
    private sealed record Remarcacao(long ProfissionalId, string Profissional, string Data, string Hora);
    private sealed record HorarioP(long ProfissionalId, string Inicio);
    private sealed record DiaP(string Data, List<HorarioP> Horarios);
    private sealed record HorariosP(List<DiaP> Dias);

    private const string Whatsapp = "(84) 98888-7777";
    private const string Jid = "5584988887777@s.whatsapp.net";
    private static readonly string Dia = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(7).ToString("yyyy-MM-dd");

    private sealed record Cenario(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof, Conexao Qr, long ConsultaId);

    /// <summary>Clínica com QR conectado, lembretes e portal ligados; o paciente marca pelo portal às
    /// 09:00 e o lembrete da véspera sai (a rodada com ele já vencido).</summary>
    private async Task<Cenario> MarcadoELembradoAsync(string marca)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "12:00" })
        })).EnsureSuccessStatusCode();
        (await dono.PutAsJsonAsync("/api/clinica", new
        {
            nome = $"Clínica {marca}", fusoHorario = "America/Fortaleza", portalAtivo = true, portalExigeAprovacao = false
        })).EnsureSuccessStatusCode();

        var qr = new Conexao
        {
            ClinicaId = c.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}",
            Status = StatusConexao.Conectado
        };
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.Conexoes.Add(qr);
            await db.SaveChangesAsync();
        }
        (await dono.PutAsJsonAsync("/api/lembretes/configuracao", new
        {
            ativo = true, vesperaAtivo = true, duasHorasAtivo = true, conexaoId = (long?)null, modeloVesperaId = (long?)null,
            modeloDuasHorasId = (long?)null, janelaInicio = "08:00", janelaFim = "20:00"
        })).EnsureSuccessStatusCode();

        (await api.CreateClient().PostAsJsonAsync($"/api/portal/{c.Slug}/marcar",
            new { profissionalId = p.Id, inicio = $"{Dia}T09:00", nome = "Marta Lopes", whatsapp = Whatsapp })).EnsureSuccessStatusCode();

        long consultaId;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id }))
        {
            consultaId = await db.Consultas.Where(x => x.ProfissionalId == p.Id).Select(x => x.Id).SingleAsync();
            await db.Lembretes.Where(l => l.ConsultaId == consultaId && l.Tipo == TipoLembrete.D1)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ProximaTentativaEm, DateTime.UtcNow.AddMinutes(-1)));
        }
        Assert.Equal(1, await api.RodarLembretesAsync(c.Id));
        return new Cenario(c, dono, p.Id, qr, consultaId);
    }

    private async Task ResponderAsync(Cenario c, string texto, string? waId = null)
    {
        var payload = PayloadEvolution.Mensagem(c.Qr.InstanceName, Jid, waId ?? "R-" + Guid.NewGuid().ToString("N"), texto,
            timestamp: DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);
        var pedido = new HttpRequestMessage(HttpMethod.Post, "/api/webhook/evolution")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        pedido.Headers.Add("X-CareIn-Segredo", ApiDeTeste.SegredoEvolution);
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().SendAsync(pedido)).StatusCode);
    }

    private static async Task<List<Mensagem>> SaidasAsync(Cenario c)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        return await db.Mensagens.Where(m => m.Direcao == DirecaoMensagem.Saida).OrderBy(m => m.Id).ToListAsync();
    }

    private static async Task<List<RespostaPaciente>> RespostasAsync(Cenario c)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        return await db.RespostasPaciente.OrderBy(r => r.Id).ToListAsync();
    }

    private static async Task<Conversa> ConversaAsync(Cenario c)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        return await db.Conversas.SingleAsync();
    }

    private async Task<Detalhe> DetalheAsync(Cenario c, long? id = null) =>
        (await (await c.Dono.GetAsync($"/api/consultas/{id ?? c.ConsultaId}")).Content.ReadFromJsonAsync<Detalhe>())!;

    [Fact]
    public async Task PONTA_A_PONTA_PORTAL_LEMBRETE_UM_NO_WHATSAPP_AGENDA_CONFIRMADA()
    {
        var c = await MarcadoELembradoAsync("RespConf");
        var lembrete = Assert.Single(await SaidasAsync(c));
        Assert.Contains("Responda 1 para confirmar", lembrete.Texto);

        await ResponderAsync(c, "1");
        Assert.Equal(1, await api.RodarRespostasAsync(c.Clinica.Id));

        var d = await DetalheAsync(c);
        Assert.Equal("confirmada", d.Consulta.Estado);
        var ev = d.Historico.Last();
        Assert.Equal("whatsapp", ev.Canal);
        Assert.Null(ev.UsuarioNome);
        Assert.Equal("portal", d.Historico.First().Canal);

        var saidas = await SaidasAsync(c);
        Assert.Equal(2, saidas.Count);
        Assert.StartsWith("Consulta confirmada", saidas[1].Texto);
        Assert.Null((await ConversaAsync(c)).AguardandoDesde);
        var r = Assert.Single(await RespostasAsync(c));
        Assert.Equal(EstadoResposta.Tratada, r.Estado);
        Assert.Equal("confirmar", r.Intencao);

        // A trilha de acesso diz o canal.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        Assert.True(await db.EventosAcesso.AnyAsync(e => e.Alvo == $"consulta:{c.ConsultaId}:confirmada:whatsapp" && e.UsuarioId == null));
    }

    [Fact]
    public async Task CANCELAR_PELO_WHATSAPP_LIBERA_A_VAGA_E_DESCARTA_O_OUTRO_LEMBRETE()
    {
        var c = await MarcadoELembradoAsync("RespCanc");
        await ResponderAsync(c, "quero cancelar");
        await api.RodarRespostasAsync(c.Clinica.Id);

        var d = await DetalheAsync(c);
        Assert.Equal("cancelada", d.Consulta.Estado);
        Assert.Equal("whatsapp", d.Historico.Last().Canal);
        var horarios = await api.CreateClient().GetFromJsonAsync<HorariosP>(
            $"/api/portal/{c.Clinica.Slug}/horarios?de={Dia}&profissionalId={c.Prof}");
        Assert.Contains(horarios!.Dias.Single().Horarios, h => h.Inicio == "09:00");

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        Assert.Equal(EstadoLembrete.Descartado,
            (await db.Lembretes.SingleAsync(l => l.ConsultaId == c.ConsultaId && l.Tipo == TipoLembrete.H2)).Estado);
    }

    [Fact]
    public async Task AMBIGUA_FICA_COM_A_RECEPCAO_SEM_ROBO_RESPONDER()
    {
        var c = await MarcadoELembradoAsync("RespAmb");
        await ResponderAsync(c, "posso levar meu filho junto?");
        await api.RodarRespostasAsync(c.Clinica.Id);

        Assert.Equal("agendada", (await DetalheAsync(c)).Consulta.Estado);
        Assert.Single(await SaidasAsync(c)); // só o lembrete
        Assert.NotNull((await ConversaAsync(c)).AguardandoDesde);
        Assert.Equal(EstadoResposta.Ambigua, Assert.Single(await RespostasAsync(c)).Estado);
    }

    [Fact]
    public async Task O_MESMO_WEBHOOK_DUAS_VEZES_AGE_UMA_VEZ()
    {
        var c = await MarcadoELembradoAsync("RespDup");
        await ResponderAsync(c, "2", "R-DUP-" + c.Clinica.Id);
        await ResponderAsync(c, "2", "R-DUP-" + c.Clinica.Id);
        Assert.Equal(1, await api.RodarRespostasAsync(c.Clinica.Id));
        Assert.Equal(2, (await SaidasAsync(c)).Count);
        Assert.Single(await RespostasAsync(c));
    }

    [Fact]
    public async Task SEM_LEMBRETE_ENVIADO_A_MENSAGEM_E_SO_CONVERSA()
    {
        var c = await MarcadoELembradoAsync("RespSem");
        // A recepção cancela antes: o "1" que chega depois não confirma nada.
        (await c.Dono.PostAsJsonAsync($"/api/consultas/{c.ConsultaId}/estado", new { estado = "cancelada" })).EnsureSuccessStatusCode();
        await ResponderAsync(c, "1");
        Assert.Equal(0, await api.RodarRespostasAsync(c.Clinica.Id));
        Assert.Empty(await RespostasAsync(c));
        Assert.Equal("cancelada", (await DetalheAsync(c)).Consulta.Estado);
    }

    [Fact]
    public async Task REMARCAR_MANDA_O_LINK_DO_PORTAL_QUE_VALE_UMA_VEZ()
    {
        var c = await MarcadoELembradoAsync("RespRem");
        await ResponderAsync(c, "3");
        await api.RodarRespostasAsync(c.Clinica.Id);

        var texto = (await SaidasAsync(c)).Last().Texto!;
        Assert.Contains($"/agendar/{c.Clinica.Slug}#r=", texto);
        var token = Regex.Match(texto, "#r=([0-9a-f]+)").Groups[1].Value;
        Assert.Equal("agendada", (await DetalheAsync(c)).Consulta.Estado); // continua marcada até escolher

        var anonimo = api.CreateClient();
        var info = await (await anonimo.PostAsJsonAsync($"/api/portal/{c.Clinica.Slug}/remarcacao", new { token }))
            .Content.ReadFromJsonAsync<Remarcacao>();
        Assert.Equal(c.Prof, info!.ProfissionalId);
        Assert.Equal("09:00", info.Hora);

        var r = await anonimo.PostAsJsonAsync($"/api/portal/{c.Clinica.Slug}/remarcacao/confirmar", new { token, inicio = $"{Dia}T10:30" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var antiga = await DetalheAsync(c);
        Assert.Equal("remarcada", antiga.Consulta.Estado);
        Assert.Equal("portal", antiga.Historico.Last().Canal);

        // Uma vez só; e o link de outra clínica não abre aqui.
        Assert.Equal(HttpStatusCode.NotFound,
            (await anonimo.PostAsJsonAsync($"/api/portal/{c.Clinica.Slug}/remarcacao/confirmar", new { token, inicio = $"{Dia}T11:00" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await anonimo.PostAsJsonAsync($"/api/portal/{c.Clinica.Slug}/remarcacao", new { token = "abc" })).StatusCode);
    }

    [Fact]
    public async Task LINK_DE_UMA_CLINICA_NAO_ABRE_NO_PORTAL_DE_OUTRA()
    {
        var a = await MarcadoELembradoAsync("RespIsoA");
        var b = await MarcadoELembradoAsync("RespIsoB");
        await ResponderAsync(a, "remarcar");
        await api.RodarRespostasAsync(a.Clinica.Id);
        var token = Regex.Match((await SaidasAsync(a)).Last().Texto!, "#r=([0-9a-f]+)").Groups[1].Value;
        Assert.Equal(HttpStatusCode.NotFound,
            (await api.CreateClient().PostAsJsonAsync($"/api/portal/{b.Clinica.Slug}/remarcacao", new { token })).StatusCode);
    }
}
