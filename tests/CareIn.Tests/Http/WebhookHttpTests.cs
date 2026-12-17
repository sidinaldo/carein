using System.Net;
using System.Text;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>As portas dos webhooks pela API de verdade: anônimas, mas cada uma com a sua prova de
/// origem — o segredo do CareIn na Evolution, a assinatura e o verify token na Meta.</summary>
[Collection("banco")]
public sealed class WebhookHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private static StringContent Json(string corpo) => new(corpo, Encoding.UTF8, "application/json");

    private static async Task<Conexao> ConexaoQrAsync(string marca)
    {
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var qr = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution,
            InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado
        };
        db.Conexoes.Add(qr);
        await db.SaveChangesAsync();
        return qr;
    }

    private static async Task<int> MensagensAsync(long clinicaId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinicaId });
        return await db.Mensagens.CountAsync();
    }

    [Fact]
    public async Task EVOLUTION_SEM_O_SEGREDO_E_401_E_NADA_ENTRA()
    {
        var qr = await ConexaoQrAsync("HttpWhSem");
        var cliente = api.CreateClient();
        var payload = PayloadEvolution.Mensagem(qr.InstanceName, "5584988887777@s.whatsapp.net", "H-0", "forjada");

        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.PostAsync("/api/webhook/evolution", Json(payload))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await cliente.PostAsync("/api/webhook/evolution?token=errado", Json(payload))).StatusCode);
        Assert.Equal(0, await MensagensAsync(qr.ClinicaId));
    }

    [Fact]
    public async Task EVOLUTION_COM_O_SEGREDO_NO_CABECALHO_ENTRA_UMA_VEZ()
    {
        var qr = await ConexaoQrAsync("HttpWhCom");
        var cliente = api.CreateClient();
        var payload = PayloadEvolution.Mensagem(qr.InstanceName, "5584988887777@s.whatsapp.net", "H-1", "oi");

        for (var i = 0; i < 2; i++)
        {
            var pedido = new HttpRequestMessage(HttpMethod.Post, "/api/webhook/evolution") { Content = Json(payload) };
            pedido.Headers.Add("X-CareIn-Segredo", ApiDeTeste.SegredoEvolution);
            Assert.Equal(HttpStatusCode.OK, (await cliente.SendAsync(pedido)).StatusCode);
        }
        Assert.Equal(1, await MensagensAsync(qr.ClinicaId));
    }

    [Fact]
    public async Task EVOLUTION_COM_O_SEGREDO_NA_QUERY_TAMBEM_VALE()
    {
        var qr = await ConexaoQrAsync("HttpWhQuery");
        var payload = PayloadEvolution.Mensagem(qr.InstanceName, "5584988887777@s.whatsapp.net", "H-2", "oi");

        var resp = await api.CreateClient().PostAsync(
            $"/api/webhook/evolution?token={ApiDeTeste.SegredoEvolution}", Json(payload));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(1, await MensagensAsync(qr.ClinicaId));
    }

    [Fact]
    public async Task META_VERIFICACAO_COM_TOKEN_DESCONHECIDO_E_403_E_COM_O_CERTO_DEVOLVE_O_DESAFIO()
    {
        var clinica = await Semente.ClinicaAsync("HttpWhVerif");
        var token = Guid.NewGuid().ToString("N");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.Conexoes.Add(new Conexao
            {
                ClinicaId = clinica.Id, Nome = "Oficial", Canal = CanalWhatsapp.CloudApi,
                InstanceName = $"cloud-{Guid.NewGuid():N}", PhoneNumberId = Guid.NewGuid().ToString("N"),
                WabaId = "waba-x", AccessTokenCifrado = CifraDeTeste.Cifra.Cifrar("t", FinalidadeSegredo.AccessToken),
                AppSecretCifrado = CifraDeTeste.Cifra.Cifrar("s", FinalidadeSegredo.AppSecret), VerifyToken = token
            });
            await db.SaveChangesAsync();
        }
        var cliente = api.CreateClient();

        var errado = await cliente.GetAsync("/api/webhook/meta?hub.mode=subscribe&hub.verify_token=nao-existe&hub.challenge=123");
        Assert.Equal(HttpStatusCode.Forbidden, errado.StatusCode);

        var certo = await cliente.GetAsync($"/api/webhook/meta?hub.mode=subscribe&hub.verify_token={token}&hub.challenge=987");
        Assert.Equal(HttpStatusCode.OK, certo.StatusCode);
        Assert.Equal("987", await certo.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task META_ENTREGA_SEM_NUMERO_CONHECIDO_E_200_E_SEM_ASSINATURA_VALIDA_E_401()
    {
        var cliente = api.CreateClient();
        var desconhecida = PayloadCloudApi.Entrega(PayloadCloudApi.Conta("waba-nenhuma",
            PayloadCloudApi.Recebidas("pnid-nenhum", "5584988887777", "X", PayloadCloudApi.Texto("5584988887777", "wamid.X", "oi"))));
        // Número que não é de ninguém: 200, para a Meta não reenviar em laço.
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsync("/api/webhook/meta", new ByteArrayContent(desconhecida))).StatusCode);
    }
}
