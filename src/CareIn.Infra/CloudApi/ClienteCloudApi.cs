using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Whatsapp;

namespace CareIn.Infra.CloudApi;

/// <summary>O numero como a Meta o descreve. `Numero` ja vem so com digitos. `Plataforma` e o
/// `platform_type`: `CLOUD_API` quando o numero ja esta registrado na API oficial.</summary>
public record NumeroCloud(
    string Numero, string? NomeVerificado, string? Qualidade, string? StatusDoNome,
    string? StatusDaVerificacao, string? Plataforma = null)
{
    /// <summary>Ja registrado na API oficial: registrar de novo pediria o PIN que o colocou la.</summary>
    public bool JaNaApiOficial => string.Equals(Plataforma, "CLOUD_API", StringComparison.OrdinalIgnoreCase);
}

/// <summary>COEX-XX: um numero da conta (WABA), como `phone_numbers` lista. `Numero` so com digitos.</summary>
public record NumeroDaWaba(string Id, string Numero, string? Plataforma);

/// <summary>Um template como a Meta o descreve: o id dela, o status (`PENDING`, `APPROVED`,
/// `REJECTED`…) e o motivo, quando recusou.</summary>
public record ModeloNaMeta(string Id, string Status, string? MotivoRejeicao);

/// <summary>A Graph API da Meta, na parte do WhatsApp (INT-XX). Interface para os testes
/// trocarem a rede por um duble.</summary>
public interface IClienteCloudApi
{
    /// <summary>Le o numero. LANCA `IntegracaoWhatsAppException` com a causa em portugues.</summary>
    Task<NumeroCloud> LerNumeroAsync(string phoneNumberId, string token, CancellationToken ct);

    /// <summary>O numero pertence a esta WABA? E o que impede cadastrar o numero de outra conta
    /// com um token que por acaso o enxerga.</summary>
    Task<bool> NumeroEstaNaWabaAsync(string wabaId, string phoneNumberId, string token, CancellationToken ct);

    /// <summary>Inscreve o app nos webhooks da WABA. Sem isso a Meta nao manda as mensagens
    /// recebidas, mesmo com a URL configurada. Idempotente.</summary>
    Task AssinarWebhooksAsync(string wabaId, string token, CancellationToken ct);

    /// <summary>`open` | `close` | `offline`, o mesmo vocabulario da Evolution — o verificador de
    /// 5 minutos, o banner e o freio de envio funcionam sem saber o canal. NUNCA LANCA.</summary>
    Task<string> EstadoAsync(string phoneNumberId, string token, CancellationToken ct);

    /// <summary>Texto livre. Devolve o id da mensagem na Meta (`wamid...`). So vale com a janela
    /// de 24h aberta — fora dela a Meta recusa (131047).</summary>
    Task<string> EnviarTextoAsync(
        string phoneNumberId, string token, string para, string texto, CancellationToken ct);

    /// <summary>Anexo: sobe o arquivo para a Meta e envia pelo id. `tipo` e `image`, `document`,
    /// `audio` ou `video`. Devolve o id da mensagem.</summary>
    Task<string> EnviarMidiaAsync(
        string phoneNumberId, string token, string para, byte[] conteudo, string mime, string tipo,
        string? nomeArquivo, string? legenda, CancellationToken ct);

    /// <summary>Baixa um anexo RECEBIDO pelo id que veio no webhook. LANCA
    /// `IntegracaoWhatsAppException` com a causa, que vai para `mensagens.erro`.</summary>
    Task<MidiaRecebida> BaixarMidiaAsync(string mediaId, string token, CancellationToken ct);

    /// <summary>Manda um template para a revisao da Meta. `corpo` JA NUMERADO (`{{1}}`), com um
    /// exemplo por variavel. Devolve o id e o status — `utility` as vezes sai aprovado na hora.</summary>
    Task<ModeloNaMeta> CriarModeloAsync(
        string wabaId, string token, string nome, string categoria, string idioma, string corpo,
        IReadOnlyList<string> exemplos, CancellationToken ct);

    /// <summary>Como esta a revisao de um template, agora.</summary>
    Task<ModeloNaMeta> LerModeloAsync(string idMeta, string token, CancellationToken ct);

    /// <summary>Envia um template aprovado, com os valores das variaveis na ordem. Devolve o wamid.</summary>
    Task<string> EnviarModeloAsync(
        string phoneNumberId, string token, string para, string nome, string idioma,
        IReadOnlyList<string> parametros, CancellationToken ct);

    /// <summary>Apaga UM template na Meta (aquele idioma, pelo id). Devolve `false` quando ele ja
    /// nao existe la — apagado no WhatsApp Manager. LANCA `IntegracaoWhatsAppException` no resto.</summary>
    Task<bool> ApagarModeloAsync(string wabaId, string token, string nome, string idMeta, CancellationToken ct);

    /// <summary>Os tiques azuis: diz a Meta que a mensagem recebida foi lida. Marca tambem as
    /// anteriores da conversa. LANCA `IntegracaoWhatsAppException` quando a Meta recusa.</summary>
    Task MarcarComoLidaAsync(string phoneNumberId, string token, string waMessageId, CancellationToken ct);

    /// <summary>Cadastro incorporado: troca o codigo que a janela da Meta devolveu pelo token da
    /// empresa do cliente. O codigo vale 30 SEGUNDOS e uma vez so. LANCA
    /// `IntegracaoWhatsAppException` com a causa em portugues.</summary>
    Task<string> TrocarCodigoAsync(string appId, string appSecret, string codigo, CancellationToken ct);

    /// <summary>Registra o numero na API oficial e liga a verificacao em duas etapas com o `pin`.
    /// So para numero que ainda NAO esta nela (`NumeroCloud.JaNaApiOficial`).</summary>
    Task RegistrarNumeroAsync(string phoneNumberId, string pin, string token, CancellationToken ct);

    /// <summary>COEX-XX: os numeros da conta, para achar o que veio do app quando a janela da Meta nao
    /// devolve o id dele. LANCA `IntegracaoWhatsAppException`.</summary>
    Task<IReadOnlyList<NumeroDaWaba>> NumerosDaWabaAsync(string wabaId, string token, CancellationToken ct);

    /// <summary>COEX-XX: pede a Meta a agenda (`smb_app_state_sync`) ou o historico (`history`) do app
    /// WhatsApp Business. So vale ate 24h depois da conexao; o resultado chega pelo webhook. LANCA
    /// `IntegracaoWhatsAppException`.</summary>
    Task PedirSincronizacaoAsync(string phoneNumberId, string tipo, string token, CancellationToken ct);

    /// <summary>LIB-XX: o portfolio (business) dono da conta (WABA), ou nulo se a Meta nao disse. Com o
    /// app do CareIn em Desenvolvimento, so conta da dono do app pode entrar. LANCA
    /// `IntegracaoWhatsAppException`.</summary>
    Task<string?> DonoDaWabaAsync(string wabaId, string token, CancellationToken ct);
}

/// <summary>===================== A GRAPH API, PELA CONEXAO OFICIAL (INT-XX) =====================
///
/// ⚠️ O TOKEN VAI NO CABECALHO `Authorization: Bearer`, NUNCA NA QUERY STRING. Query string aparece
/// em log de proxy, de balanceador e de erro — o mesmo cuidado do `ClienteMeta` das conversoes.
///
/// ⚠️ A VERSAO E FIXA (`Versao`). A Meta aposenta cada versao uns dois anos depois de lancar; trocar e
/// uma decisao, nao um efeito colateral de atualizar pacote.
///
/// Os ids entram no caminho ESCAPADOS: vem do formulario do cliente, e um `/` ali mudaria o recurso.
/// ===========================================================================================</summary>
public class ClienteCloudApi(HttpClient http, ILogger<ClienteCloudApi> log) : IClienteCloudApi
{
    /// <summary>Graph API v25.0, de fevereiro de 2026.</summary>
    public const string Versao = "v25.0";

    public async Task<NumeroCloud> LerNumeroAsync(string phoneNumberId, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(phoneNumberId)}"
                    + "?fields=display_phone_number,verified_name,quality_rating,name_status,code_verification_status,platform_type";

        using var resposta = await EnviarAsync(HttpMethod.Get, caminho, token, ct);
        var corpo = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(corpo));

        using var doc = JsonDocument.Parse(corpo);
        var raiz = doc.RootElement;
        var exibido = Texto(raiz, "display_phone_number") ?? "";

        return new NumeroCloud(
            new string(exibido.Where(char.IsAsciiDigit).ToArray()),
            Texto(raiz, "verified_name"),
            Texto(raiz, "quality_rating"),
            Texto(raiz, "name_status"),
            Texto(raiz, "code_verification_status"),
            Texto(raiz, "platform_type"));
    }

    public async Task<bool> NumeroEstaNaWabaAsync(
        string wabaId, string phoneNumberId, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(wabaId)}/phone_numbers?fields=id&limit=100";

        using var resposta = await EnviarAsync(HttpMethod.Get, caminho, token, ct);
        var corpo = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(corpo));

        using var doc = JsonDocument.Parse(corpo);
        if (!doc.RootElement.TryGetProperty("data", out var dados) || dados.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var item in dados.EnumerateArray())
        {
            if (Texto(item, "id") == phoneNumberId) return true;
        }
        return false;
    }

    public async Task AssinarWebhooksAsync(string wabaId, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(wabaId)}/subscribed_apps";

        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, token, ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(await resposta.Content.ReadAsStringAsync(ct)));
    }

    // ==================================================================== cadastro incorporado
    /// <summary>===================== A TROCA DO CODIGO (cadastro incorporado) =====================
    ///
    /// ⚠️ POST COM OS PARAMETROS NO CORPO, nunca na URL. A documentacao mostra um GET com
    /// `client_secret` e `code` na query string — e a URL inteira aparece em log de proxy e no log
    /// do proprio HttpClient. O segredo do app do CareIn vale para TODOS os clientes.
    ///
    /// Sem `Authorization`: quem se identifica aqui e o app, pelo par id + segredo.
    /// ===========================================================================================</summary>
    public async Task<string> TrocarCodigoAsync(
        string appId, string appSecret, string codigo, CancellationToken ct)
    {
        var caminho = $"{Versao}/oauth/access_token";
        using var conteudo = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = appId,
            ["client_secret"] = appSecret,
            ["code"] = codigo
        });

        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, null, ct, conteudo);
        var corpo = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
        {
            var codigoMeta = CodigoDaMeta(corpo);
            // Id ou segredo do app errados: e configuracao do SERVIDOR, nao algo que o cliente
            // resolva clicando de novo.
            if (codigoMeta is 1 or 101)
                log.LogError("A Meta recusou o app do CareIn na troca do codigo (codigo {Codigo}). "
                           + "Confira Meta:AppId e Meta:AppSecret.", codigoMeta);
            throw new IntegracaoWhatsAppException(ErroDaTroca(codigoMeta));
        }

        using var doc = JsonDocument.Parse(corpo);
        return Texto(doc.RootElement, "access_token")
            ?? throw new IntegracaoWhatsAppException(
                "A Meta não devolveu o acesso ao número. Clique em Conectar com a Meta de novo.");
    }

    public async Task RegistrarNumeroAsync(string phoneNumberId, string pin, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(phoneNumberId)}/register";
        using var conteudo = JsonContent.Create(new { messaging_product = "whatsapp", pin });

        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, token, ct, conteudo);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(await resposta.Content.ReadAsStringAsync(ct)));
    }

    // ==================================================================== coexistencia (COEX-XX)
    public async Task<IReadOnlyList<NumeroDaWaba>> NumerosDaWabaAsync(
        string wabaId, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(wabaId)}/phone_numbers"
                    + "?fields=id,display_phone_number,platform_type&limit=100";

        using var resposta = await EnviarAsync(HttpMethod.Get, caminho, token, ct);
        var corpo = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(corpo));

        var numeros = new List<NumeroDaWaba>();
        using var doc = JsonDocument.Parse(corpo);
        if (!doc.RootElement.TryGetProperty("data", out var dados) || dados.ValueKind != JsonValueKind.Array)
            return numeros;

        foreach (var item in dados.EnumerateArray())
        {
            var id = Texto(item, "id");
            if (id == null) continue;
            var exibido = Texto(item, "display_phone_number") ?? "";
            numeros.Add(new NumeroDaWaba(
                id, new string(exibido.Where(char.IsAsciiDigit).ToArray()), Texto(item, "platform_type")));
        }
        return numeros;
    }

    public async Task PedirSincronizacaoAsync(
        string phoneNumberId, string tipo, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(phoneNumberId)}/smb_app_data";
        using var conteudo = JsonContent.Create(new { messaging_product = "whatsapp", sync_type = tipo });

        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, token, ct, conteudo);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(await resposta.Content.ReadAsStringAsync(ct)));
    }

    // ==================================================================== o dono da conta (LIB-XX)
    public async Task<string?> DonoDaWabaAsync(string wabaId, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(wabaId)}?fields=id,name,owner_business_info";

        using var resposta = await EnviarAsync(HttpMethod.Get, caminho, token, ct);
        var corpo = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(corpo));

        using var doc = JsonDocument.Parse(corpo);
        if (!doc.RootElement.TryGetProperty("owner_business_info", out var dono)
            || dono.ValueKind != JsonValueKind.Object
            || !dono.TryGetProperty("id", out var id))
            return null;

        // O id vem como texto; numero tambem vale.
        if (id.ValueKind == JsonValueKind.String) return id.GetString();
        if (id.ValueKind == JsonValueKind.Number) return id.GetRawText();
        return null;
    }

    /// <summary>O erro da troca do codigo. O 100 aqui e o codigo vencido ou ja usado — e nao
    /// "numero nao encontrado", que e o que ele quer dizer no resto (`PorCodigo`).</summary>
    internal static string ErroDaTroca(int? codigo)
    {
        if (codigo == 100)
            return "A autorização da Meta vale 30 segundos e só pode ser usada uma vez. "
                 + "Clique em Conectar com a Meta de novo.";
        if (codigo is 1 or 101)
            return "A ligação do CareIn com a Meta está com problema. Fale com o suporte do CareIn.";
        if (codigo != null)
            return $"A Meta recusou a autorização (código {codigo}). Clique em Conectar com a Meta de novo; "
                 + "se repetir, fale com o suporte.";
        return "A Meta recusou a autorização. Clique em Conectar com a Meta de novo.";
    }

    public async Task<string> EstadoAsync(string phoneNumberId, string token, CancellationToken ct)
    {
        try
        {
            var caminho = $"{Versao}/{Uri.EscapeDataString(phoneNumberId)}?fields=id";
            using var resposta = await EnviarAsync(HttpMethod.Get, caminho, token, ct);

            if (resposta.IsSuccessStatusCode) return "open";

            // 5xx e limite de taxa sao problema da Meta, nao do numero: `offline`, como a Evolution
            // fora do ar. O resto (token vencido, numero removido) e o numero que caiu.
            var codigo = (int)resposta.StatusCode;
            if (codigo >= 500 || resposta.StatusCode == HttpStatusCode.TooManyRequests) return "offline";
            return "close";
        }
        catch (IntegracaoWhatsAppException)
        {
            return "offline";
        }
    }

    // ==================================================================== envio
    public async Task<string> EnviarTextoAsync(
        string phoneNumberId, string token, string para, string texto, CancellationToken ct)
    {
        // `preview_url` desligado: o vendedor nao escolheu mostrar a pre-visualizacao do link, e
        // ela muda o tamanho do balao no celular do cliente.
        var corpo = new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to = para,
            type = "text",
            text = new { body = texto, preview_url = false }
        };
        return await PostarMensagemAsync(phoneNumberId, token, corpo, ct);
    }

    public async Task<string> EnviarMidiaAsync(
        string phoneNumberId, string token, string para, byte[] conteudo, string mime, string tipo,
        string? nomeArquivo, string? legenda, CancellationToken ct)
    {
        var mediaId = await SubirMidiaAsync(phoneNumberId, token, conteudo, mime, nomeArquivo, ct);

        // A Meta nao aceita legenda em audio, e o nome do arquivo so tem efeito em documento.
        var anexo = new Dictionary<string, object> { ["id"] = mediaId };
        if (tipo != "audio" && !string.IsNullOrWhiteSpace(legenda)) anexo["caption"] = legenda;
        if (tipo == "document" && !string.IsNullOrWhiteSpace(nomeArquivo)) anexo["filename"] = nomeArquivo;

        var corpo = new Dictionary<string, object>
        {
            ["messaging_product"] = "whatsapp",
            ["recipient_type"] = "individual",
            ["to"] = para,
            ["type"] = tipo,
            [tipo] = anexo
        };
        return await PostarMensagemAsync(phoneNumberId, token, corpo, ct);
    }

    /// <summary>O arquivo vai PRIMEIRO para a Meta, que devolve um id; a mensagem cita o id. Por
    /// link exigiria o arquivo publico na internet — e o anexo de um cliente nao e publico.</summary>
    private async Task<string> SubirMidiaAsync(
        string phoneNumberId, string token, byte[] conteudo, string mime, string? nomeArquivo,
        CancellationToken ct)
    {
        using var formulario = new MultipartFormDataContent();
        formulario.Add(new StringContent("whatsapp"), "messaging_product");
        formulario.Add(new StringContent(mime), "type");
        var arquivo = new ByteArrayContent(conteudo);
        arquivo.Headers.ContentType = new MediaTypeHeaderValue(mime);
        formulario.Add(arquivo, "file", string.IsNullOrWhiteSpace(nomeArquivo) ? "arquivo" : nomeArquivo);

        var caminho = $"{Versao}/{Uri.EscapeDataString(phoneNumberId)}/media";
        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, token, ct, formulario);
        var texto = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(texto));

        using var doc = JsonDocument.Parse(texto);
        var id = Texto(doc.RootElement, "id");
        if (id == null) throw new IntegracaoWhatsAppException("A Meta aceitou o arquivo mas não devolveu o id dele.");
        return id;
    }

    private async Task<string> PostarMensagemAsync(
        string phoneNumberId, string token, object corpo, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(phoneNumberId)}/messages";
        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, token, ct, JsonContent.Create(corpo));

        // A conexao pode cair DEPOIS de a Meta aceitar: ler o corpo e parte do envio (BUG-XX).
        string texto;
        try
        {
            texto = await resposta.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw new IntegracaoWhatsAppException(
                "A Meta não respondeu. Tente de novo em alguns minutos.", ex, incerto: true);
        }

        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(texto)) { CodigoMeta = CodigoDaMeta(texto) };

        // `messages[0].id` e o wamid: e por ele que os status (entregue, lido) voltam pelo webhook.
        using var doc = JsonDocument.Parse(texto);
        if (doc.RootElement.TryGetProperty("messages", out var mensagens)
            && mensagens.ValueKind == JsonValueKind.Array
            && mensagens.GetArrayLength() > 0)
        {
            var id = Texto(mensagens[0], "id");
            if (id != null) return id;
        }
        // ⚠️ 2xx SEM ID AINDA E "SAIU" (BUG-XX). Lancar aqui virava falha, e a drenagem mandava de
        // novo uma mensagem que a Meta ja tinha aceitado. Mesmo trato da Evolution: registra o envio
        // sem o id, e o custo e nao casar o status (entregue, lido) depois.
        log.LogWarning("A Meta aceitou a mensagem mas nao devolveu o id dela. Corpo: {Corpo}", texto);
        return "";
    }

    // ==================================================================== templates
    public async Task<ModeloNaMeta> CriarModeloAsync(
        string wabaId, string token, string nome, string categoria, string idioma, string corpo,
        IReadOnlyList<string> exemplos, CancellationToken ct)
    {
        // A Meta exige um exemplo por variavel na revisao; sem variavel, o `example` nao vai.
        var componente = new Dictionary<string, object> { ["type"] = "BODY", ["text"] = corpo };
        if (exemplos.Count > 0)
            componente["example"] = new { body_text = new[] { exemplos } };

        var pedido = new
        {
            name = nome,
            language = idioma,
            category = categoria.ToUpperInvariant(),
            components = new[] { componente }
        };

        var caminho = $"{Versao}/{Uri.EscapeDataString(wabaId)}/message_templates";
        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, token, ct, JsonContent.Create(pedido));
        var texto = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDoModelo(texto));

        using var doc = JsonDocument.Parse(texto);
        var id = Texto(doc.RootElement, "id")
            ?? throw new IntegracaoWhatsAppException("A Meta aceitou o modelo mas não devolveu o id dele.");
        return new ModeloNaMeta(id, Texto(doc.RootElement, "status") ?? "PENDING", null);
    }

    public async Task<ModeloNaMeta> LerModeloAsync(string idMeta, string token, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(idMeta)}?fields=id,status,rejected_reason";
        using var resposta = await EnviarAsync(HttpMethod.Get, caminho, token, ct);
        var texto = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDoModelo(texto));

        using var doc = JsonDocument.Parse(texto);
        return new ModeloNaMeta(
            Texto(doc.RootElement, "id") ?? idMeta,
            Texto(doc.RootElement, "status") ?? "PENDING",
            Texto(doc.RootElement, "rejected_reason"));
    }

    public async Task<string> EnviarModeloAsync(
        string phoneNumberId, string token, string para, string nome, string idioma,
        IReadOnlyList<string> parametros, CancellationToken ct)
    {
        var modelo = new Dictionary<string, object>
        {
            ["name"] = nome,
            ["language"] = new { code = idioma }
        };
        if (parametros.Count > 0)
        {
            modelo["components"] = new[]
            {
                new
                {
                    type = "body",
                    parameters = parametros.Select(p => new { type = "text", text = p }).ToArray()
                }
            };
        }

        var corpo = new Dictionary<string, object>
        {
            ["messaging_product"] = "whatsapp",
            ["recipient_type"] = "individual",
            ["to"] = para,
            ["type"] = "template",
            ["template"] = modelo
        };
        return await PostarMensagemAsync(phoneNumberId, token, corpo, ct);
    }

    /// <summary>`hsm_id` JUNTO com `name`: so o nome apagaria o template em TODOS os idiomas.
    ///
    /// Se a Meta recusa, a pergunta seguinte e se ele ainda existe la: quem o apagou no WhatsApp
    /// Manager nao pode ficar com um template que nunca mais sai da lista do CareIn. A Graph API
    /// responde 100 para id que nao existe.</summary>
    public async Task<bool> ApagarModeloAsync(
        string wabaId, string token, string nome, string idMeta, CancellationToken ct)
    {
        var caminho = $"{Versao}/{Uri.EscapeDataString(wabaId)}/message_templates"
                    + $"?hsm_id={Uri.EscapeDataString(idMeta)}&name={Uri.EscapeDataString(nome)}";

        using var resposta = await EnviarAsync(HttpMethod.Delete, caminho, token, ct);
        if (resposta.IsSuccessStatusCode) return true;
        var texto = await resposta.Content.ReadAsStringAsync(ct);

        using var leitura = await EnviarAsync(
            HttpMethod.Get, $"{Versao}/{Uri.EscapeDataString(idMeta)}?fields=id", token, ct);
        if (!leitura.IsSuccessStatusCode
            && CodigoDaMeta(await leitura.Content.ReadAsStringAsync(ct)) == 100)
            return false;

        throw new IntegracaoWhatsAppException(ErroDoModelo(texto));
    }

    public async Task MarcarComoLidaAsync(
        string phoneNumberId, string token, string waMessageId, CancellationToken ct)
    {
        var corpo = new { messaging_product = "whatsapp", status = "read", message_id = waMessageId };
        var caminho = $"{Versao}/{Uri.EscapeDataString(phoneNumberId)}/messages";

        using var resposta = await EnviarAsync(HttpMethod.Post, caminho, token, ct, JsonContent.Create(corpo));
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(await resposta.Content.ReadAsStringAsync(ct)));
    }

    // ==================================================================== midia recebida
    public async Task<MidiaRecebida> BaixarMidiaAsync(string mediaId, string token, CancellationToken ct)
    {
        // 1. O id vira uma URL temporaria (expira em minutos), com o tipo e o tamanho.
        using var resposta = await EnviarAsync(HttpMethod.Get, $"{Versao}/{Uri.EscapeDataString(mediaId)}", token, ct);
        var texto = await resposta.Content.ReadAsStringAsync(ct);
        if (!resposta.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException(ErroDaMeta(texto));

        string? url;
        string? mime;
        long tamanho = 0;
        using (var doc = JsonDocument.Parse(texto))
        {
            url = Texto(doc.RootElement, "url");
            mime = Texto(doc.RootElement, "mime_type");
            if (doc.RootElement.TryGetProperty("file_size", out var t) && t.ValueKind == JsonValueKind.Number)
                tamanho = t.GetInt64();
        }

        // Antes de baixar: um video de 100 MB nao entra, e baixa-lo para recusar depois so gasta banda.
        if (tamanho > ValidadorMidia.TamanhoMaximoBytes)
            throw new IntegracaoWhatsAppException(
                $"O anexo tem {ValidadorMidia.Megas(tamanho)} MB, acima do limite de "
              + $"{ValidadorMidia.Megas(ValidadorMidia.TamanhoMaximoBytes)} MB.");

        // ⚠️ O TOKEN SO VAI PARA A META. A URL vem na resposta; se um dia ela apontasse para fora,
        // o `Authorization` iria junto para um terceiro.
        if (url == null || !EhDaMeta(url))
            throw new IntegracaoWhatsAppException("A Meta não devolveu um endereço válido para o anexo.");

        // 2. A URL tambem exige o token.
        using var arquivo = await EnviarAsync(HttpMethod.Get, url, token, ct);
        if (!arquivo.IsSuccessStatusCode)
            throw new IntegracaoWhatsAppException($"A Meta não entregou o anexo (HTTP {(int)arquivo.StatusCode}).");

        var bytes = await arquivo.Content.ReadAsByteArrayAsync(ct);
        return new MidiaRecebida(Convert.ToBase64String(bytes), mime, null);
    }

    private static bool EhDaMeta(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;

        var host = uri.Host;
        return host.EndsWith(".fbsbx.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".facebook.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".whatsapp.net", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".fbcdn.net", StringComparison.OrdinalIgnoreCase);
    }

    // ==================================================================== apoio
    /// <summary>`token` nulo = sem `Authorization` (so a troca do codigo, que se identifica pelo app).</summary>
    private async Task<HttpResponseMessage> EnviarAsync(
        HttpMethod metodo, string caminho, string? token, CancellationToken ct,
        HttpContent? conteudo = null)
    {
        using var pedido = new HttpRequestMessage(metodo, caminho);
        if (token != null) pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        pedido.Content = conteudo;

        try
        {
            return await http.SendAsync(pedido, ct);
        }
        catch (HttpRequestException ex)
        {
            throw SemResposta(ex, metodo, caminho);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // Timeout do HttpClient. Cancelamento de quem chamou continua subindo como esta.
            throw SemResposta(ex, metodo, caminho);
        }
    }

    private IntegracaoWhatsAppException SemResposta(Exception ex, HttpMethod metodo, string caminho)
    {
        log.LogWarning(ex, "A Graph API da Meta nao respondeu ({Metodo} {Recurso}).",
            metodo, caminho.Split('?')[0]);
        // `incerto`: so importa no envio de mensagem — ver `FalhaDeRede` (BUG-XX).
        return new IntegracaoWhatsAppException(
            "A Meta não respondeu. Tente de novo em alguns minutos.", ex, FalhaDeRede.PodeTerChegado(ex));
    }

    /// <summary>O `error.code` do corpo de erro da Graph API, ou nulo.</summary>
    internal static int? CodigoDaMeta(string corpo)
    {
        try
        {
            using var doc = JsonDocument.Parse(corpo);
            if (doc.RootElement.TryGetProperty("error", out var erro) && erro.ValueKind == JsonValueKind.Object
                && erro.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number)
                return c.GetInt32();
        }
        catch (JsonException)
        {
            // Corpo que nao e JSON: sem codigo.
        }
        return null;
    }

    /// <summary>O erro da Graph API em portugues. Codigo desconhecido sai com o NUMERO, e nao com o
    /// `message` dela, que e em ingles (BUG-XX): o numero e o que o suporte precisa.</summary>
    internal static string ErroDaMeta(string corpo)
    {
        int? codigo = null;
        string? mensagem = null;

        try
        {
            using var doc = JsonDocument.Parse(corpo);
            if (doc.RootElement.TryGetProperty("error", out var erro) && erro.ValueKind == JsonValueKind.Object)
            {
                if (erro.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number)
                    codigo = c.GetInt32();
                mensagem = Texto(erro, "message");
            }
        }
        catch (JsonException)
        {
            // Corpo que nao e JSON: cai na mensagem generica.
        }

        if (PorCodigo(codigo) is { } conhecido) return conhecido;
        if (codigo != null)
            return $"A Meta recusou o envio (código {codigo}). Tente de novo; se repetir, mande este código ao suporte.";
        if (mensagem != null)
            return "A Meta recusou o pedido. Tente de novo; se repetir, fale com o suporte.";
        return "A Meta recusou o pedido.";
    }

    /// <summary>O erro conhecido da Meta, em portugues — o mesmo para a resposta do envio e para o
    /// status `failed` que chega pelo webhook. Nulo quando o codigo nao e um destes.</summary>
    internal static string? PorCodigo(int? codigo)
    {
        if (codigo == 190)
            return "A conexão com a Meta venceu ou não vale mais para esta conta. Reconecte o número.";
        if (codigo == 100)
            return "A Meta não encontrou este número com esta chave de acesso. Confira a identificação do número (Phone Number ID) e a conta (WABA ID).";
        if (codigo == 10 || codigo == 200)
            return "A chave de acesso não tem permissão de WhatsApp. Ela precisa de whatsapp_business_messaging e whatsapp_business_management.";
        // O numero de TESTE da Meta so envia para ate 5 telefones cadastrados no app. "Tente de novo"
        // nao resolve: o caminho e cadastrar o telefone la, ou usar o numero real.
        if (codigo == 131030)
            return "O número de teste da Meta só envia para os telefones da lista de destinatários do app. "
                 + "Cadastre este telefone lá (até 5) ou use o número real.";
        if (codigo == 131047)
            return "O paciente não escreve há mais de 24 horas: só dá para enviar um modelo aprovado pela Meta.";
        if (codigo == 131026)
            return "A Meta não conseguiu entregar: o número pode não ter WhatsApp ou não aceitar mensagens comerciais.";
        if (codigo == 131056)
            return "Muitas mensagens seguidas para o mesmo paciente. Espere um pouco e tente de novo.";
        if (codigo == 130429 || codigo == 80007)
            return "A Meta limitou o envio deste número agora. Tente de novo em alguns minutos.";
        if (codigo == 131048)
            return "A Meta limitou este número por denúncias de spam. Confira a qualidade dele no painel da Meta.";
        if (codigo == 133010)
            return "Este número não está registrado no WhatsApp oficial. Conclua o registro no painel da Meta.";
        // ===== O REGISTRO DO NUMERO (cadastro incorporado) =====
        // O 133005 e o caso que mais acontece: o numero ja tem verificacao em duas etapas, com um PIN
        // que o CareIn nao conhece. Quem desliga e o dono do numero, no WhatsApp Manager.
        if (codigo == 133005)
            return "Este número já tem verificação em duas etapas com outro PIN. Desligue a verificação "
                 + "em duas etapas do número no WhatsApp Manager e conecte de novo.";
        if (codigo == 133006)
            return "A Meta pediu para confirmar o número de novo. Confirme no WhatsApp Manager e conecte de novo.";
        if (codigo == 133008)
            return "Muitas tentativas de PIN neste número. Espere algumas horas e conecte de novo.";
        if (codigo == 133009)
            return "O PIN foi tentado rápido demais. Espere um pouco e conecte de novo.";
        if (codigo == 133015)
            return "Este número foi apagado há pouco e ainda não pode ser registrado. Espere alguns minutos e conecte de novo.";
        if (codigo == 133016)
            return "Este número foi registrado muitas vezes nos últimos dias. A Meta libera de novo em até 72 horas.";
        if (codigo == 132000)
            return "O número de variáveis não bate com o modelo aprovado na Meta.";
        if (codigo == 132001)
            return "A Meta não achou este modelo aprovado neste idioma. Confira o status dele no menu WhatsApp.";
        if (codigo == 132015)
            return "A Meta pausou este modelo por baixa qualidade. Ele não pode ser enviado agora.";
        if (codigo == 132016)
            return "A Meta desativou este modelo por baixa qualidade. Crie outro.";
        if (codigo == 131049)
            return "A Meta segurou esta mensagem para não cansar o paciente com mensagens de marketing. Tente outro dia.";
        if (codigo == 131050)
            return "O paciente pediu para não receber mensagens de marketing desta clínica.";
        if (codigo == 131042)
            return "Há um problema no pagamento da conta do WhatsApp Business. Confira no painel da Meta.";
        if (codigo == 368)
            return "A Meta bloqueou este número por um tempo, por violação de política. Confira no painel da Meta.";
        return null;
    }

    /// <summary>O erro da revisao de template. O 100 aqui e a Meta recusando o PEDIDO (nome repetido,
    /// texto fora da regra) — e nao "numero nao encontrado", que e o que ele quer dizer no resto.</summary>
    internal static string ErroDoModelo(string corpo)
    {
        int? codigo = null;
        string? mensagem = null;
        string? detalhe = null;

        try
        {
            using var doc = JsonDocument.Parse(corpo);
            if (doc.RootElement.TryGetProperty("error", out var erro) && erro.ValueKind == JsonValueKind.Object)
            {
                if (erro.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number)
                    codigo = c.GetInt32();
                mensagem = Texto(erro, "message");
                detalhe = Texto(erro, "error_user_msg");
            }
        }
        catch (JsonException)
        {
            // Corpo que nao e JSON: cai no erro generico.
        }

        if (codigo == 100)
            return "A Meta recusou o modelo: " + (detalhe ?? mensagem ?? "pedido inválido.");
        return ErroDaMeta(corpo);
    }

    private static string? Texto(JsonElement no, string campo)
    {
        if (no.ValueKind != JsonValueKind.Object) return null;
        if (!no.TryGetProperty(campo, out var v)) return null;
        if (v.ValueKind != JsonValueKind.String) return null;
        return v.GetString();
    }
}
