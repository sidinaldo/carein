using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using CareIn.Core.Servicos;
using CareIn.Infra.CloudApi;

namespace CareIn.Tests.Unidade.Whatsapp;

/// <summary>A GRAPH API PELA CONEXAO OFICIAL (INT-XX).
///
/// Sem rede: um `HttpMessageHandler` falso guarda o pedido e devolve o corpo que a Meta devolveria.
/// O que importa provar e o que sai daqui — versao fixa, token no cabecalho e nunca na URL — e
/// como a resposta volta em portugues.</summary>
public class ClienteCloudApiTests
{
    private sealed class Handler(HttpStatusCode codigo, string corpo) : HttpMessageHandler
    {
        public HttpRequestMessage? Pedido { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            Pedido = pedido;
            return Task.FromResult(new HttpResponseMessage(codigo) { Content = new StringContent(corpo) });
        }
    }

    private sealed class HandlerQueQuebra : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct) =>
            throw new HttpRequestException("sem rede");
    }

    private static (ClienteCloudApi Cliente, Handler Handler) Novo(HttpStatusCode codigo, string corpo)
    {
        var handler = new Handler(codigo, corpo);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        return (new ClienteCloudApi(http, NullLogger<ClienteCloudApi>.Instance), handler);
    }

    [Fact]
    public async Task LE_O_NUMERO_COM_O_TOKEN_NO_CABECALHO_E_NUNCA_NA_URL()
    {
        var (cliente, handler) = Novo(HttpStatusCode.OK, """
            { "display_phone_number": "+55 84 91234-5678", "verified_name": "Loja Teste",
              "quality_rating": "GREEN", "id": "1090000000001" }
            """);

        var numero = await cliente.LerNumeroAsync("1090000000001", "EAAG-segredo", default);

        Assert.Equal("5584912345678", numero.Numero);
        Assert.Equal("Loja Teste", numero.NomeVerificado);
        Assert.Equal("GREEN", numero.Qualidade);

        var url = handler.Pedido!.RequestUri!.ToString();
        Assert.StartsWith($"https://graph.facebook.com/{ClienteCloudApi.Versao}/1090000000001?", url);
        Assert.DoesNotContain("EAAG", url);
        Assert.Equal("Bearer", handler.Pedido.Headers.Authorization!.Scheme);
        Assert.Equal("EAAG-segredo", handler.Pedido.Headers.Authorization.Parameter);
    }

    /// <summary>O erro da Meta chega em portugues e com a causa — e o que o formulario mostra.</summary>
    [Theory]
    [InlineData("""{"error":{"message":"Invalid OAuth access token.","code":190}}""", "Reconecte o número")]
    [InlineData("""{"error":{"message":"Unsupported get request.","code":100}}""", "Phone Number ID")]
    // Código desconhecido sai com o NÚMERO, e não com o `message` em inglês (BUG-XX).
    [InlineData("""{"error":{"message":"Algo novo","code":999}}""", "A Meta recusou o envio (código 999)")]
    [InlineData("""{"error":{"message":"Healthy ecosystem","code":131049}}""", "não cansar o paciente")]
    [InlineData("""{"error":{"message":"Recipient phone number not in allowed list","code":131030}}""", "lista de destinatários")]
    [InlineData("nao e json", "A Meta recusou o pedido.")]
    public async Task O_ERRO_DA_META_VOLTA_EM_PORTUGUES(string corpo, string trecho)
    {
        var (cliente, _) = Novo(HttpStatusCode.BadRequest, corpo);

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.LerNumeroAsync("1090000000001", "tok", default));

        Assert.Contains(trecho, erro.Message);
    }

    /// <summary>BUG-XX: o envio recusado traz o código da Meta na exceção — é por ele que o roteador
    /// reconhece o 131030 da lista de destinatários.</summary>
    [Fact]
    public async Task O_ENVIO_RECUSADO_TRAZ_O_CODIGO_DA_META()
    {
        var (cliente, _) = Novo(HttpStatusCode.BadRequest, """{"error":{"message":"not in allowed list","code":131030}}""");

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.EnviarTextoAsync("1090000000001", "tok", "558494281968", "oi", default));

        Assert.Equal(131030, erro.CodigoMeta);
        Assert.False(erro.Incerto);
    }

    [Theory]
    [InlineData("""{"data":[{"id":"111"},{"id":"1090000000001"}]}""", true)]
    [InlineData("""{"data":[{"id":"111"}]}""", false)]
    [InlineData("""{"data":[]}""", false)]
    public async Task CONFERE_SE_O_NUMERO_E_DA_WABA(string corpo, bool esperado)
    {
        var (cliente, handler) = Novo(HttpStatusCode.OK, corpo);

        Assert.Equal(esperado, await cliente.NumeroEstaNaWabaAsync("2090000000001", "1090000000001", "tok", default));
        Assert.Contains("/2090000000001/phone_numbers", handler.Pedido!.RequestUri!.AbsolutePath);
    }

    /// <summary>O mesmo vocabulario da Evolution, para o verificador e o banner nao saberem o
    /// canal: token caido e o numero que caiu (`close`); a Meta fora do ar e problema nosso
    /// (`offline`).</summary>
    [Theory]
    [InlineData(HttpStatusCode.OK, "open")]
    [InlineData(HttpStatusCode.Unauthorized, "close")]
    [InlineData(HttpStatusCode.BadRequest, "close")]
    [InlineData(HttpStatusCode.TooManyRequests, "offline")]
    [InlineData(HttpStatusCode.InternalServerError, "offline")]
    public async Task O_ESTADO_FALA_A_LINGUA_DA_EVOLUTION(HttpStatusCode codigo, string esperado)
    {
        var (cliente, _) = Novo(codigo, "{}");
        Assert.Equal(esperado, await cliente.EstadoAsync("1090000000001", "tok", default));
    }

    // ==================================================================== envio (etapa 5)
    /// <summary>Guarda cada pedido com o corpo LIDO na hora — o conteudo e descartado depois do
    /// envio — e responde conforme o recurso: o upload devolve o id do arquivo, a mensagem devolve
    /// o wamid.</summary>
    private sealed class HandlerDeEnvio : HttpMessageHandler
    {
        public List<(string Caminho, string? Tipo, string Corpo)> Pedidos { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            var corpo = pedido.Content == null ? "" : await pedido.Content.ReadAsStringAsync(ct);
            Pedidos.Add((pedido.RequestUri!.AbsolutePath, pedido.Content?.Headers.ContentType?.MediaType, corpo));

            var caminho = pedido.RequestUri.AbsolutePath;
            string resposta;
            if (caminho.EndsWith("/media")) resposta = """{"id":"MIDIA-1"}""";
            else if (caminho.EndsWith("/messages"))
                resposta = """{"messaging_product":"whatsapp","messages":[{"id":"wamid.ABC"}]}""";
            else if (caminho.EndsWith("/message_templates"))
                resposta = """{"id":"594425479261596","status":"PENDING","category":"UTILITY"}""";
            else
                resposta = """{"id":"594425479261596","status":"REJECTED","rejected_reason":"INVALID_FORMAT"}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(resposta) };
        }
    }

    private static (ClienteCloudApi Cliente, HandlerDeEnvio Handler) ParaEnvio()
    {
        var handler = new HandlerDeEnvio();
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        return (new ClienteCloudApi(http, NullLogger<ClienteCloudApi>.Instance), handler);
    }

    [Fact]
    public async Task O_TEXTO_SAI_COM_O_DESTINO_E_DEVOLVE_O_WAMID()
    {
        var (cliente, handler) = ParaEnvio();

        var id = await cliente.EnviarTextoAsync("1090000000001", "tok", "558488887777", "Oi, tudo bem?", default);

        Assert.Equal("wamid.ABC", id);
        var (caminho, _, corpo) = Assert.Single(handler.Pedidos);
        Assert.Equal($"/{ClienteCloudApi.Versao}/1090000000001/messages", caminho);
        Assert.Contains("\"to\":\"558488887777\"", corpo);
        Assert.Contains("\"type\":\"text\"", corpo);
        Assert.Contains("\"body\":\"Oi, tudo bem?\"", corpo);
        Assert.Contains("\"preview_url\":false", corpo);
    }

    /// <summary>O anexo vai PRIMEIRO para a Meta (multipart), e a mensagem cita o id — o arquivo do
    /// cliente nao precisa ficar publico na internet.</summary>
    [Fact]
    public async Task O_ANEXO_SOBE_PRIMEIRO_E_A_MENSAGEM_CITA_O_ID()
    {
        var (cliente, handler) = ParaEnvio();

        var id = await cliente.EnviarMidiaAsync(
            "1090000000001", "tok", "558488887777", [1, 2, 3], "application/pdf", "document",
            "proposta.pdf", "Segue a proposta", default);

        Assert.Equal("wamid.ABC", id);
        Assert.Equal(2, handler.Pedidos.Count);
        Assert.EndsWith("/1090000000001/media", handler.Pedidos[0].Caminho);
        Assert.Equal("multipart/form-data", handler.Pedidos[0].Tipo);

        var mensagem = handler.Pedidos[1].Corpo;
        Assert.Contains("\"type\":\"document\"", mensagem);
        Assert.Contains("\"id\":\"MIDIA-1\"", mensagem);
        Assert.Contains("\"caption\":\"Segue a proposta\"", mensagem);
        Assert.Contains("\"filename\":\"proposta.pdf\"", mensagem);
    }

    /// <summary>A Meta nao aceita legenda em audio: mandada, a nota de voz e recusada.</summary>
    [Fact]
    public async Task O_AUDIO_SAI_SEM_LEGENDA()
    {
        var (cliente, handler) = ParaEnvio();

        await cliente.EnviarMidiaAsync(
            "1090000000001", "tok", "558488887777", [1, 2, 3], "audio/ogg", "audio", null, "legenda", default);

        Assert.DoesNotContain("caption", handler.Pedidos[1].Corpo);
        Assert.Contains("\"type\":\"audio\"", handler.Pedidos[1].Corpo);
    }

    /// <summary>Se mesmo assim a Meta recusar pela janela (131047), a falha gravada na linha diz o
    /// motivo em portugues.</summary>
    [Fact]
    public async Task A_JANELA_FECHADA_DA_META_VOLTA_EM_PORTUGUES()
    {
        var (cliente, _) = Novo(HttpStatusCode.BadRequest,
            """{"error":{"message":"Re-engagement message","code":131047}}""");

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.EnviarTextoAsync("1090000000001", "tok", "5584988887777", "oi", default));

        Assert.Contains("mais de 24 horas", erro.Message);
    }

    [Fact]
    public async Task SEM_REDE_O_ESTADO_E_OFFLINE_E_A_LEITURA_EXPLICA()
    {
        var http = new HttpClient(new HandlerQueQuebra()) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var cliente = new ClienteCloudApi(http, NullLogger<ClienteCloudApi>.Instance);

        Assert.Equal("offline", await cliente.EstadoAsync("1090000000001", "tok", default));

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.LerNumeroAsync("1090000000001", "tok", default));
        Assert.Contains("não respondeu", erro.Message);
    }

    // ==================================================================== templates (etapa 7)
    /// <summary>O template vai para a revisao com a categoria em maiusculas, o corpo NUMERADO e um
    /// exemplo por variavel — sem o exemplo, a Meta recusa o pedido.</summary>
    [Fact]
    public async Task O_TEMPLATE_VAI_PARA_A_REVISAO_COM_A_CATEGORIA_E_OS_EXEMPLOS()
    {
        var (cliente, handler) = ParaEnvio();

        var criado = await cliente.CriarModeloAsync(
            "2090000000001", "tok", "boas_vindas", "utility", "pt_BR",
            "Olá {{1}}, aqui é da {{2}}. Podemos ajudar?", ["Maria", "Loja Exemplo"], default);

        Assert.Equal(new ModeloNaMeta("594425479261596", "PENDING", null), criado);
        var (caminho, _, corpo) = Assert.Single(handler.Pedidos);
        Assert.Equal($"/{ClienteCloudApi.Versao}/2090000000001/message_templates", caminho);
        Assert.Contains("\"name\":\"boas_vindas\"", corpo);
        Assert.Contains("\"language\":\"pt_BR\"", corpo);
        Assert.Contains("\"category\":\"UTILITY\"", corpo);
        Assert.Contains("\"type\":\"BODY\"", corpo);
        Assert.Contains("\"body_text\":[[\"Maria\",\"Loja Exemplo\"]]", corpo);
    }

    /// <summary>Sem variavel, o `example` nao vai: a Meta recusa exemplo que nao tem onde entrar.</summary>
    [Fact]
    public async Task TEMPLATE_SEM_VARIAVEL_VAI_SEM_EXEMPLO()
    {
        var (cliente, handler) = ParaEnvio();

        await cliente.CriarModeloAsync("2090000000001", "tok", "aviso", "utility", "pt_BR",
            "Seu pedido saiu para entrega.", [], default);

        Assert.DoesNotContain("example", Assert.Single(handler.Pedidos).Corpo);
    }

    [Fact]
    public async Task A_REVISAO_E_LIDA_PELO_ID_DA_META()
    {
        var (cliente, handler) = ParaEnvio();

        var lido = await cliente.LerModeloAsync("594425479261596", "tok", default);

        Assert.Equal(new ModeloNaMeta("594425479261596", "REJECTED", "INVALID_FORMAT"), lido);
        Assert.Equal($"/{ClienteCloudApi.Versao}/594425479261596", Assert.Single(handler.Pedidos).Caminho);
    }

    [Fact]
    public async Task O_TEMPLATE_SAI_COM_O_NOME_O_IDIOMA_E_OS_VALORES_NA_ORDEM()
    {
        var (cliente, handler) = ParaEnvio();

        var id = await cliente.EnviarModeloAsync(
            "1090000000001", "tok", "558488887777", "boas_vindas", "pt_BR", ["Maria", "Loja Exemplo"], default);

        Assert.Equal("wamid.ABC", id);
        var corpo = Assert.Single(handler.Pedidos).Corpo;
        Assert.Contains("\"type\":\"template\"", corpo);
        Assert.Contains("\"name\":\"boas_vindas\"", corpo);
        Assert.Contains("\"language\":{\"code\":\"pt_BR\"}", corpo);
        Assert.Contains(
            "\"parameters\":[{\"type\":\"text\",\"text\":\"Maria\"},{\"type\":\"text\",\"text\":\"Loja Exemplo\"}]",
            corpo);
    }

    /// <summary>O 100 na revisao de template e a Meta recusando o PEDIDO — e nao "numero nao
    /// encontrado", que e o que ele quer dizer no resto da API.</summary>
    [Fact]
    public async Task A_RECUSA_DO_TEMPLATE_DIZ_O_MOTIVO_DA_META()
    {
        var (cliente, _) = Novo(HttpStatusCode.BadRequest, """
            {"error":{"message":"Invalid parameter","code":100,
              "error_user_msg":"Já existe conteúdo neste idioma."}}
            """);

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(() => cliente.CriarModeloAsync(
            "2090000000001", "tok", "boas_vindas", "utility", "pt_BR", "Olá {{1}}!", ["Maria"], default));

        Assert.Equal("A Meta recusou o modelo: Já existe conteúdo neste idioma.", erro.Message);
    }

    [Theory]
    [InlineData(132001, "não achou este modelo")]
    [InlineData(132015, "pausou")]
    [InlineData(132000, "variáveis")]
    public async Task O_ERRO_DO_ENVIO_DE_TEMPLATE_VOLTA_EM_PORTUGUES(int codigo, string trecho)
    {
        var (cliente, _) = Novo(HttpStatusCode.BadRequest,
            "{\"error\":{\"message\":\"x\",\"code\":" + codigo + "}}");

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(() => cliente.EnviarModeloAsync(
            "1090000000001", "tok", "558488887777", "boas_vindas", "pt_BR", ["Maria"], default));

        Assert.Contains(trecho, erro.Message);
    }

    // ==================================================================== cadastro incorporado
    /// <summary>Guarda o pedido LIDO na hora — o corpo é descartado depois do envio.</summary>
    private sealed class HandlerQueLe(HttpStatusCode codigo, string resposta) : HttpMessageHandler
    {
        public HttpMethod? Metodo { get; private set; }
        public string? Url { get; private set; }
        public string? Autorizacao { get; private set; }
        public string? TipoDoCorpo { get; private set; }
        public string Corpo { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            Metodo = pedido.Method;
            Url = pedido.RequestUri!.ToString();
            Autorizacao = pedido.Headers.Authorization?.ToString();
            TipoDoCorpo = pedido.Content?.Headers.ContentType?.MediaType;
            Corpo = pedido.Content == null ? "" : await pedido.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(codigo) { Content = new StringContent(resposta) };
        }
    }

    private static (ClienteCloudApi Cliente, HandlerQueLe Handler) QueLe(HttpStatusCode codigo, string resposta)
    {
        var handler = new HandlerQueLe(codigo, resposta);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        return (new ClienteCloudApi(http, NullLogger<ClienteCloudApi>.Instance), handler);
    }

    /// <summary>⚠️ O SEGREDO DO APP NUNCA NA URL: ela aparece em log de proxy e do HttpClient, e o
    /// segredo do Nexora vale para todos os clientes. A troca vai por POST, com tudo no corpo.</summary>
    [Fact]
    public async Task A_TROCA_DO_CODIGO_VAI_POR_POST_COM_O_SEGREDO_NO_CORPO()
    {
        var (cliente, handler) = QueLe(HttpStatusCode.OK, """{"access_token":"EAAG-do-cliente","token_type":"bearer"}""");

        var token = await cliente.TrocarCodigoAsync("111222333", "segredo-do-app", "codigo-da-janela", default);

        Assert.Equal("EAAG-do-cliente", token);
        Assert.Equal(HttpMethod.Post, handler.Metodo);
        Assert.Equal($"https://graph.facebook.com/{ClienteCloudApi.Versao}/oauth/access_token", handler.Url);
        Assert.Null(handler.Autorizacao);
        Assert.Equal("application/x-www-form-urlencoded", handler.TipoDoCorpo);
        Assert.Contains("client_id=111222333", handler.Corpo);
        Assert.Contains("client_secret=segredo-do-app", handler.Corpo);
        Assert.Contains("code=codigo-da-janela", handler.Corpo);
    }

    /// <summary>O 100 aqui é o código vencido ou já usado — e não "confira o Phone Number ID", que é
    /// o que ele quer dizer no resto. O 1 e o 101 são o app do Nexora mal configurado.</summary>
    [Theory]
    [InlineData(100, "30 segundos")]
    [InlineData(101, "está com problema")]
    [InlineData(1, "está com problema")]
    [InlineData(4, "código 4")]
    public async Task A_TROCA_RECUSADA_DIZ_O_QUE_FAZER(int codigo, string trecho)
    {
        var (cliente, _) = QueLe(HttpStatusCode.BadRequest,
            "{\"error\":{\"message\":\"x\",\"type\":\"OAuthException\",\"code\":" + codigo + "}}");

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.TrocarCodigoAsync("111222333", "segredo-do-app", "codigo", default));

        Assert.Contains(trecho, erro.Message);
        Assert.DoesNotContain("Phone Number ID", erro.Message);
        Assert.DoesNotContain("segredo-do-app", erro.Message);
    }

    /// <summary>COEX-XX: o pedido da agenda e do histórico do app vai por POST, com o tipo no corpo e o
    /// token no cabeçalho.</summary>
    [Theory]
    [InlineData("smb_app_state_sync")]
    [InlineData("history")]
    public async Task O_PEDIDO_DO_APP_LEVA_O_TIPO_NO_CORPO_E_O_TOKEN_NO_CABECALHO(string tipo)
    {
        var (cliente, handler) = QueLe(HttpStatusCode.OK, """{"request_id":"r-1"}""");

        await cliente.PedirSincronizacaoAsync("1090000000001", tipo, "EAAG-do-cliente", default);

        Assert.Equal(HttpMethod.Post, handler.Metodo);
        Assert.Equal($"https://graph.facebook.com/{ClienteCloudApi.Versao}/1090000000001/smb_app_data", handler.Url);
        Assert.Equal("Bearer EAAG-do-cliente", handler.Autorizacao);
        Assert.Contains("\"messaging_product\":\"whatsapp\"", handler.Corpo);
        Assert.Contains($"\"sync_type\":\"{tipo}\"", handler.Corpo);
    }

    [Fact]
    public async Task OS_NUMEROS_DA_CONTA_VEM_COM_ID_NUMERO_E_PLATAFORMA()
    {
        var (cliente, handler) = QueLe(HttpStatusCode.OK,
            """{"data":[{"id":"1090000000001","display_phone_number":"+55 84 98843-1844","platform_type":"CLOUD_API"},{"display_phone_number":"sem id"}]}""");

        var numeros = await cliente.NumerosDaWabaAsync("2090000000001", "EAAG-do-cliente", default);

        var n = Assert.Single(numeros);
        Assert.Equal("1090000000001", n.Id);
        Assert.Equal("5584988431844", n.Numero);
        Assert.Equal("CLOUD_API", n.Plataforma);
        Assert.StartsWith($"https://graph.facebook.com/{ClienteCloudApi.Versao}/2090000000001/phone_numbers", handler.Url);
        Assert.Equal("Bearer EAAG-do-cliente", handler.Autorizacao);
    }

    /// <summary>LIB-XX: o dono da conta vem de `owner_business_info.id`, com o token no cabeçalho.</summary>
    [Theory]
    [InlineData("""{"id":"2090000000001","name":"Conta","owner_business_info":{"id":"1456455006382667","name":"Softio"}}""", "1456455006382667")]
    [InlineData("""{"id":"2090000000001","owner_business_info":{"id":1456455006382667}}""", "1456455006382667")]
    [InlineData("""{"id":"2090000000001","name":"Conta"}""", null)]
    public async Task O_DONO_DA_CONTA_VEM_DO_OWNER_BUSINESS_INFO(string resposta, string? dono)
    {
        var (cliente, handler) = QueLe(HttpStatusCode.OK, resposta);

        Assert.Equal(dono, await cliente.DonoDaWabaAsync("2090000000001", "EAAG-do-cliente", default));
        Assert.Equal(
            $"https://graph.facebook.com/{ClienteCloudApi.Versao}/2090000000001?fields=id,name,owner_business_info",
            handler.Url);
        Assert.Equal("Bearer EAAG-do-cliente", handler.Autorizacao);
    }

    [Fact]
    public async Task O_REGISTRO_LEVA_O_PIN_NO_CORPO_E_O_TOKEN_NO_CABECALHO()
    {
        var (cliente, handler) = QueLe(HttpStatusCode.OK, """{"success":true}""");

        await cliente.RegistrarNumeroAsync("1090000000001", "123456", "EAAG-do-cliente", default);

        Assert.Equal(HttpMethod.Post, handler.Metodo);
        Assert.Equal($"https://graph.facebook.com/{ClienteCloudApi.Versao}/1090000000001/register", handler.Url);
        Assert.Equal("Bearer EAAG-do-cliente", handler.Autorizacao);
        Assert.Contains("\"messaging_product\":\"whatsapp\"", handler.Corpo);
        Assert.Contains("\"pin\":\"123456\"", handler.Corpo);
    }

    /// <summary>O 133005 é o que mais acontece: o número já tem verificação em duas etapas com um PIN
    /// que o Nexora não conhece. A frase diz o que o dono do número faz.</summary>
    [Theory]
    [InlineData(133005, "Desligue a verificação em duas etapas")]
    [InlineData(133016, "72 horas")]
    public async Task O_REGISTRO_RECUSADO_DIZ_O_QUE_FAZER(int codigo, string trecho)
    {
        var (cliente, _) = QueLe(HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"x\",\"code\":" + codigo + "}}");

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.RegistrarNumeroAsync("1090000000001", "123456", "tok", default));

        Assert.Contains(trecho, erro.Message);
    }

    /// <summary>`platform_type` diz se o número já está na API oficial — e é o que decide se ele é
    /// registrado (registrar de novo pediria um PIN que o Nexora não guarda).</summary>
    [Fact]
    public async Task A_LEITURA_DO_NUMERO_DIZ_SE_ELE_JA_ESTA_NA_API_OFICIAL()
    {
        var (cliente, handler) = Novo(HttpStatusCode.OK,
            """{ "display_phone_number": "+55 84 91234-5678", "platform_type": "CLOUD_API" }""");

        Assert.True((await cliente.LerNumeroAsync("1090000000001", "tok", default)).JaNaApiOficial);
        Assert.Contains("platform_type", handler.Pedido!.RequestUri!.ToString());

        var (fora, _) = Novo(HttpStatusCode.OK,
            """{ "display_phone_number": "+55 84 91234-5678", "platform_type": "NOT_APPLICABLE" }""");
        Assert.False((await fora.LerNumeroAsync("1090000000001", "tok", default)).JaNaApiOficial);
    }

    // ==================================================================== tiques azuis e apagar template
    /// <summary>Responde, na ordem, as respostas da fila — e guarda o metodo, a URL e o corpo de cada
    /// pedido. Para o que faz mais de uma chamada (apagar, e perguntar se ainda existe).</summary>
    private sealed class HandlerEmSequencia(params (HttpStatusCode Codigo, string Corpo)[] respostas)
        : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Codigo, string Corpo)> fila = new(respostas);

        public List<(HttpMethod Metodo, string Url, string Corpo)> Pedidos { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            var corpo = pedido.Content == null ? "" : await pedido.Content.ReadAsStringAsync(ct);
            Pedidos.Add((pedido.Method, pedido.RequestUri!.ToString(), corpo));
            var (codigo, resposta) = fila.Dequeue();
            return new HttpResponseMessage(codigo) { Content = new StringContent(resposta) };
        }
    }

    private static (ClienteCloudApi Cliente, HandlerEmSequencia Handler) EmSequencia(
        params (HttpStatusCode Codigo, string Corpo)[] respostas)
    {
        var handler = new HandlerEmSequencia(respostas);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        return (new ClienteCloudApi(http, NullLogger<ClienteCloudApi>.Instance), handler);
    }

    [Fact]
    public async Task A_LEITURA_VAI_COMO_STATUS_READ_DA_MENSAGEM_RECEBIDA()
    {
        var (cliente, handler) = EmSequencia((HttpStatusCode.OK, """{"success":true}"""));

        await cliente.MarcarComoLidaAsync("1090000000001", "tok", "wamid.DO-CLIENTE", default);

        var (metodo, url, corpo) = Assert.Single(handler.Pedidos);
        Assert.Equal(HttpMethod.Post, metodo);
        Assert.Equal($"https://graph.facebook.com/{ClienteCloudApi.Versao}/1090000000001/messages", url);
        Assert.Contains("\"messaging_product\":\"whatsapp\"", corpo);
        Assert.Contains("\"status\":\"read\"", corpo);
        Assert.Contains("\"message_id\":\"wamid.DO-CLIENTE\"", corpo);
    }

    [Fact]
    public async Task A_LEITURA_RECUSADA_VOLTA_EM_PORTUGUES()
    {
        var (cliente, _) = EmSequencia(
            (HttpStatusCode.Unauthorized, """{"error":{"message":"Invalid OAuth access token.","code":190}}"""));

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.MarcarComoLidaAsync("1090000000001", "tok", "wamid.X", default));
        Assert.Contains("Reconecte o número", erro.Message);
    }

    /// <summary>`hsm_id` JUNTO com `name`: so o nome apagaria o template em todos os idiomas.</summary>
    [Fact]
    public async Task APAGAR_O_TEMPLATE_LEVA_O_ID_E_O_NOME_NA_CONTA()
    {
        var (cliente, handler) = EmSequencia((HttpStatusCode.OK, """{"success":true}"""));

        Assert.True(await cliente.ApagarModeloAsync("2090000000001", "tok", "retomada", "594425479261596", default));

        var (metodo, url, _) = Assert.Single(handler.Pedidos);
        Assert.Equal(HttpMethod.Delete, metodo);
        Assert.Equal(
            $"https://graph.facebook.com/{ClienteCloudApi.Versao}/2090000000001/message_templates"
          + "?hsm_id=594425479261596&name=retomada", url);
    }

    /// <summary>Apagado no WhatsApp Manager: a Meta recusa o DELETE, e a leitura pelo id responde 100.
    /// Devolve `false`, e o Nexora apaga o dele.</summary>
    [Fact]
    public async Task TEMPLATE_QUE_JA_NAO_EXISTE_NA_META_DEVOLVE_FALSE()
    {
        var (cliente, handler) = EmSequencia(
            (HttpStatusCode.BadRequest, """{"error":{"message":"Template not found","code":100}}"""),
            (HttpStatusCode.BadRequest, """{"error":{"message":"Unsupported get request.","code":100,"error_subcode":33}}"""));

        Assert.False(await cliente.ApagarModeloAsync("2090000000001", "tok", "retomada", "594425479261596", default));
        Assert.Equal(HttpMethod.Get, handler.Pedidos[1].Metodo);
        Assert.Contains("/594425479261596?fields=id", handler.Pedidos[1].Url);
    }

    /// <summary>Ele ainda existe la, e a Meta recusou apagar: a recusa sobe, e o Nexora nao apaga o dele.</summary>
    [Fact]
    public async Task RECUSA_DE_APAGAR_TEMPLATE_QUE_EXISTE_SOBE()
    {
        var (cliente, _) = EmSequencia(
            (HttpStatusCode.Forbidden, """{"error":{"message":"Permissions error","code":200}}"""),
            (HttpStatusCode.OK, """{"id":"594425479261596"}"""));

        var erro = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(
            () => cliente.ApagarModeloAsync("2090000000001", "tok", "retomada", "594425479261596", default));
        Assert.Contains("permissão", erro.Message);
    }
}
