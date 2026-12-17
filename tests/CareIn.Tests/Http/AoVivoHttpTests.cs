using System.Net.Http.Json;
using System.Threading.Channels;
using CareIn.Tests.Infra;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace CareIn.Tests.Http;

/// <summary>Fase 2, bloco 7: o aviso ao vivo. Marcar avisa a agenda de quem vê a agenda DA MESMA
/// clínica; mensagem lida avisa quem atende conversas; o aviso não leva dado; sem token, não conecta.</summary>
[Collection("banco")]
public sealed class AoVivoHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Consulta(long Id);

    private sealed class Ouvinte : IAsyncDisposable
    {
        public HubConnection Conexao { get; }
        public Channel<string> Agenda { get; } = Channel.CreateUnbounded<string>();
        public Channel<bool> Conversas { get; } = Channel.CreateUnbounded<bool>();

        public Ouvinte(ApiDeTeste api, string token)
        {
            Conexao = new HubConnectionBuilder()
                .WithUrl(new Uri(api.Server.BaseAddress, "/hub/clinica"), o =>
                {
                    o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                    o.Transports = HttpTransportType.LongPolling;
                    o.AccessTokenProvider = () => Task.FromResult<string?>(token);
                })
                .Build();
            Conexao.On<System.Text.Json.JsonElement>("agenda", p => Agenda.Writer.TryWrite(p.GetRawText()));
            Conexao.On("conversas", () => Conversas.Writer.TryWrite(true));
        }

        public async ValueTask DisposeAsync() => await Conexao.DisposeAsync();
    }

    private static async Task<T?> EsperarAsync<T>(Channel<T> canal, int ms = 5000)
    {
        using var cts = new CancellationTokenSource(ms);
        try { return await canal.Reader.ReadAsync(cts.Token); }
        catch (OperationCanceledException) { return default; }
    }

    [Fact]
    public async Task MARCAR_AVISA_A_AGENDA_DA_MESMA_CLINICA_SEM_LEVAR_DADO()
    {
        var a = await Semente.ClinicaAsync("AoVivoA");
        var b = await Semente.ClinicaAsync("AoVivoB");
        var dono = await api.ComoAsync(a.Dono.Email);
        var prof = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Viva" })).Content.ReadFromJsonAsync<Prof>())!;
        await dono.PutAsJsonAsync($"/api/profissionais/{prof.Id}/grade", new { turnos = new[] { new { diaSemana = 1, inicio = "08:00", fim = "12:00" } } });

        await using var recepcao = new Ouvinte(api, await api.TokenAsync(a.Recepcionista.Email));
        await using var medico = new Ouvinte(api, await api.TokenAsync(a.Medico.Email));
        await using var outraClinica = new Ouvinte(api, await api.TokenAsync(b.Dono.Email));
        await Task.WhenAll(recepcao.Conexao.StartAsync(), medico.Conexao.StartAsync(), outraClinica.Conexao.StartAsync());

        var r = await dono.PostAsJsonAsync("/api/consultas", new
        {
            profissionalId = prof.Id, paciente = new { nome = "Paciente Secreto", telefone = "(84) 98888-1234" }, inicio = "2030-03-11T08:00"
        });
        Assert.Equal(System.Net.HttpStatusCode.Created, r.StatusCode);

        var aviso = await EsperarAsync(recepcao.Agenda);
        Assert.Equal($"{{\"profissionalId\":{prof.Id}}}", aviso);
        Assert.NotNull(await EsperarAsync(medico.Agenda));           // o médico vê a agenda
        Assert.Null(await EsperarAsync(outraClinica.Agenda, 800));    // a outra clínica, nada
        Assert.DoesNotContain("Secreto", aviso);
    }

    [Fact]
    public async Task CONVERSAS_SO_PARA_QUEM_ATENDE_E_SEM_TOKEN_NAO_CONECTA()
    {
        var c = await Semente.ClinicaAsync("AoVivoConv");
        await using var recepcao = new Ouvinte(api, await api.TokenAsync(c.Recepcionista.Email));
        await using var medico = new Ouvinte(api, await api.TokenAsync(c.Medico.Email));
        await Task.WhenAll(recepcao.Conexao.StartAsync(), medico.Conexao.StartAsync());

        // Um bloqueio da clínica inteira avisa a agenda (sem profissional).
        var dono = await api.ComoAsync(c.Dono.Email);
        await dono.PostAsJsonAsync("/api/bloqueios", new { tipo = "sala", inicio = "2030-03-11T08:00", fim = "2030-03-11T09:00" });
        Assert.Equal("{\"profissionalId\":null}", await EsperarAsync(recepcao.Agenda));

        // A conversa é da recepção: o médico não recebe aviso de conversas.
        var avisos = api.Services.GetService(typeof(CareIn.Core.IAvisosAoVivo)) as CareIn.Core.IAvisosAoVivo;
        await avisos!.ConversasMudaramAsync(c.Id);
        Assert.True(await EsperarAsync(recepcao.Conversas));
        Assert.False(await EsperarAsync(medico.Conversas, 800));

        await using var anonimo = new Ouvinte(api, "token-falso");
        await Assert.ThrowsAnyAsync<Exception>(() => anonimo.Conexao.StartAsync());
    }
}
