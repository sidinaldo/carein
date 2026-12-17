using System.Net;
using System.Security.Cryptography;
using System.Text;
using CareIn.Core.Seguranca;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Evolution;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Infra;

/// <summary>A Evolution de mentira: responde ao `whatsappNumbers` e aos envios, e guarda o caminho de
/// cada pedido. É o `HttpClient` de verdade do `ClienteEvolution` que fala com ela.</summary>
public sealed class EvolutionDeTeste : HttpMessageHandler
{
    public List<string> Pedidos { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        var caminho = pedido.RequestUri!.AbsolutePath;
        Pedidos.Add(caminho);
        if (pedido.Content != null) await pedido.Content.ReadAsStringAsync(ct);

        var json = caminho.Contains("/chat/whatsappNumbers/")
            ? """[{"exists":true,"jid":"5584988887777@s.whatsapp.net","number":"5584988887777"}]"""
            : caminho.Contains("/message/send")
                ? """{"key":{"id":"EVO-1","remoteJid":"5584988887777@s.whatsapp.net","fromMe":true}}"""
                : """{"instance":{"state":"open"}}""";
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    public ClienteEvolution Cliente() =>
        new(new HttpClient(this) { BaseAddress = new Uri("http://evolution.teste/") }, NullLogger<ClienteEvolution>.Instance);

    public int Envios => Pedidos.Count(p => p.Contains("/message/send"));
}

/// <summary>A Graph API de mentira: guarda os envios e devolve um wamid. O resto não é usado aqui.</summary>
public sealed class CloudApiDeTeste : IClienteCloudApi
{
    public List<(string PhoneNumberId, string Para, string Oque)> Envios { get; } = [];

    public Task<string> EnviarTextoAsync(string phoneNumberId, string token, string para, string texto, CancellationToken ct)
    {
        Envios.Add((phoneNumberId, para, "texto:" + texto));
        return Task.FromResult("wamid.TEXTO");
    }

    public Task<string> EnviarModeloAsync(string phoneNumberId, string token, string para, string nome, string idioma,
        IReadOnlyList<string> parametros, CancellationToken ct)
    {
        Envios.Add((phoneNumberId, para, "modelo:" + nome));
        return Task.FromResult("wamid.MODELO");
    }

    public Task<string> EnviarMidiaAsync(string phoneNumberId, string token, string para, byte[] conteudo, string mime,
        string tipo, string? nomeArquivo, string? legenda, CancellationToken ct)
    {
        Envios.Add((phoneNumberId, para, "midia:" + tipo));
        return Task.FromResult("wamid.MIDIA");
    }

    public Task<string> EstadoAsync(string phoneNumberId, string token, CancellationToken ct) => Task.FromResult("open");
    public Task MarcarComoLidaAsync(string phoneNumberId, string token, string waMessageId, CancellationToken ct) => Task.CompletedTask;

    /// <summary>As chamadas de conferência e onboarding, em ordem (sem o token).</summary>
    public List<string> Chamadas { get; } = [];
    public bool NumeroNaWaba { get; set; } = true;
    public string Plataforma { get; set; } = "NOT_APPLICABLE";

    public Task<NumeroCloud> LerNumeroAsync(string phoneNumberId, string token, CancellationToken ct)
    {
        Chamadas.Add("ler:" + phoneNumberId);
        return Task.FromResult(new NumeroCloud("15550001111", "Clínica de Teste", "GREEN", null, null, Plataforma));
    }

    public Task<bool> NumeroEstaNaWabaAsync(string wabaId, string phoneNumberId, string token, CancellationToken ct)
    {
        Chamadas.Add("na-waba:" + wabaId);
        return Task.FromResult(NumeroNaWaba);
    }

    public Task AssinarWebhooksAsync(string wabaId, string token, CancellationToken ct)
    {
        Chamadas.Add("assinar:" + wabaId);
        return Task.CompletedTask;
    }

    public Task<MidiaRecebida> BaixarMidiaAsync(string mediaId, string token, CancellationToken ct) => throw new NotSupportedException();
    public Task<ModeloNaMeta> CriarModeloAsync(string wabaId, string token, string nome, string categoria, string idioma,
        string corpo, IReadOnlyList<string> exemplos, CancellationToken ct) => throw new NotSupportedException();
    public Task<ModeloNaMeta> LerModeloAsync(string idMeta, string token, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ApagarModeloAsync(string wabaId, string token, string nome, string idMeta, CancellationToken ct) => throw new NotSupportedException();

    public Task<string> TrocarCodigoAsync(string appId, string appSecret, string codigo, CancellationToken ct)
    {
        Chamadas.Add("trocar-codigo");
        return Task.FromResult("token-da-meta");
    }

    public Task RegistrarNumeroAsync(string phoneNumberId, string pin, string token, CancellationToken ct)
    {
        Chamadas.Add("registrar:" + phoneNumberId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<NumeroDaWaba>> NumerosDaWabaAsync(string wabaId, string token, CancellationToken ct) => throw new NotSupportedException();

    public Task PedirSincronizacaoAsync(string phoneNumberId, string tipo, string token, CancellationToken ct)
    {
        Chamadas.Add("sincronizar:" + tipo);
        return Task.CompletedTask;
    }

    public Task<string?> DonoDaWabaAsync(string wabaId, string token, CancellationToken ct) => Task.FromResult<string?>("portfolio-teste");
}

public static class CifraDeTeste
{
    public static readonly CifraSegredos Cifra =
        new(new OpcoesCifra { ChaveCifra = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) });
}
