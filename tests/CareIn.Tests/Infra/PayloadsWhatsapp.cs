using System.Text;

namespace CareIn.Tests.Infra;

// Copiado dos testes do Nexora (FakesWhatsapp.cs): os payloads da Evolution e da Cloud API como eles
// chegam. As fixtures do webhook (bloco 3) montam as entregas daqui.

/// <summary>Monta os payloads da Evolution como ela realmente manda. Ter isso num lugar so evita
/// que cada teste invente um formato ligeiramente diferente e o conjunto pare de provar que o
/// parse funciona.</summary>
public static class PayloadEvolution
{
    /// <param name="citando">O `wa_message_id` da mensagem CITADA. ⚠️ O caminho e
    /// `data.contextInfo.stanzaId`, e nao `data.message.contextInfo` — medido contra os payloads
    /// reais do banco de desenvolvimento do Nexora, onde as tres entradas com citacao resolvem so por ele.</param>
    public static string Mensagem(
        string instancia, string remoteJid, string waId, string? texto,
        bool fromMe = false, string? pushName = null, long? timestamp = null,
        string messageType = "conversation", string? citando = null) => $$"""
        {
          "event": "messages.upsert",
          "instance": "{{instancia}}",
          "data": {
            "key": { "id": "{{waId}}", "remoteJid": "{{remoteJid}}", "fromMe": {{(fromMe ? "true" : "false")}} },
            "pushName": {{(pushName is null ? "null" : $"\"{pushName}\"")}},
            "messageType": "{{messageType}}",
            "message": { "conversation": {{(texto is null ? "null" : $"\"{texto}\"")}} },
            {{(citando is null ? "" : $"\"contextInfo\": {{ \"stanzaId\": \"{citando}\" }},")}}
            "messageTimestamp": {{timestamp ?? 1780000000}}
          }
        }
        """;

    public static string Midia(
        string instancia, string remoteJid, string waId, string mimetype,
        string? legenda = null, string messageType = "imageMessage") => $$"""
        {
          "event": "messages.upsert",
          "instance": "{{instancia}}",
          "data": {
            "key": { "id": "{{waId}}", "remoteJid": "{{remoteJid}}", "fromMe": false },
            "messageType": "{{messageType}}",
            "message": {
              "imageMessage": {
                "mimetype": "{{mimetype}}",
                "fileName": "foto.jpg",
                "caption": {{(legenda is null ? "null" : $"\"{legenda}\"")}}
              }
            },
            "messageTimestamp": 1780000000
          }
        }
        """;

    /// <summary>Um payload com o nó `message` ESCRITO À MÃO (REC-2).
    ///
    /// Os outros helpers montam os dois formatos que o Nexora já sabia ler. Este existe para os
    /// tipos que ela NÃO sabia — template, figurinha, localização, reação — e para o tipo
    /// inventado que prova que o desconhecido não some.</summary>
    public static string Bruta(
        string instancia, string remoteJid, string waId, string messageType, string messageJson,
        bool fromMe = false) => $$"""
        {
          "event": "messages.upsert",
          "instance": "{{instancia}}",
          "data": {
            "key": { "id": "{{waId}}", "remoteJid": "{{remoteJid}}", "fromMe": {{(fromMe ? "true" : "false")}} },
            "messageType": "{{messageType}}",
            "message": {{messageJson}},
            "messageTimestamp": 1780000000
          }
        }
        """;

    /// <summary>O template REAL que o contato (83) 95278-7173 mandou, reduzido ao que importa.
    ///
    /// O payload de verdade tem 48 KB — a chave `mediaKey` sozinha é um objeto com 32 campos
    /// numerados. O que decide o comportamento é a forma: `templateMessage.hydratedTemplate` com
    /// `hydratedContentText` e `hydratedButtons`.</summary>
    public const string TemplateDoSorteio = """
        {
          "templateMessage": {
            "templateId": "1755223438925433",
            "hydratedTemplate": {
              "templateId": "1755223438925433",
              "imageMessage": { "mimetype": "image/jpeg", "width": 1086, "height": 1448 },
              "hydratedContentText": "Chegou uma nova atualização sobre o sorteio de R$ 2 milhões acontece hoje, às 21h\n\nClique para ver mais detalhes 👇🏻",
              "hydratedButtons": [
                { "index": 0, "urlButton": { "displayText": "Mais informações", "url": "https://w.meta.me/s/21NW8gsIBSIylxC" } }
              ]
            }
          },
          "messageContextInfo": { "deviceListMetadataVersion": 2 }
        }
        """;

    /// <summary>A reação REAL colhida do banco: o cliente reagiu a uma mensagem NOSSA com 😘.</summary>
    public const string ReacaoBeijo = """
        {
          "reactionMessage": {
            "key": { "id": "AC748DC5DCC3182D5E37880CB8E0D671", "fromMe": true, "remoteJid": "233727858876576@lid" },
            "text": "😘"
          },
          "messageContextInfo": { "deviceListMetadataVersion": 2 }
        }
        """;

    /// <summary>A EDIÇÃO REAL colhida do banco: o contato (84) 9425-9023 corrigiu "Falr" para
    /// "Fale". Reduzida à forma que decide o comportamento — `encIv` e `encPayload` são objetos
    /// de bytes numerados, e o original tem 131 deles.
    ///
    /// ⚠️ O `targetMessageKey` vem do ponto de vista de QUEM EDITOU: `fromMe: true` e o
    /// `remoteJid` é o LID do NOSSO número. Só o `id` serve para achar a original.</summary>
    public static string Edicao(
        string instancia, string remoteJid, string waId, string alvo,
        bool fromMe = false, long timestamp = 1780000060) => $$"""
        {
          "event": "messages.upsert",
          "instance": "{{instancia}}",
          "data": {
            "key": { "id": "{{waId}}", "remoteJid": "{{remoteJid}}", "fromMe": {{(fromMe ? "true" : "false")}} },
            "messageType": "secretEncryptedMessage",
            "message": {
              "secretEncryptedMessage": {
                "encIv": { "0": 197, "1": 48, "2": 95 },
                "encPayload": { "0": 49, "1": 145, "2": 212 },
                "secretEncType": 2,
                "targetMessageKey": { "id": "{{alvo}}", "fromMe": true, "remoteJid": "229381888831529@lid" }
              },
              "messageContextInfo": { "deviceListMetadataVersion": 2 }
            },
            "messageTimestamp": {{timestamp}}
          }
        }
        """;

    // ---- A EDIÇÃO REAL, CIFRADA ----
    /// <summary>Os bytes de verdade do "Falr" → "Fale": o `messageSecret` da original e o conteúdo
    /// cifrado da edição, colhidos do banco de desenvolvimento do Nexora. Abrem com `LidQueAbre` — o LID do contato, que
    /// a Evolution só entrega na confirmação de entrega — e com mais nenhum JID.
    ///
    /// É o que prova que a decifragem bate com o formato do WhatsApp, e não só consigo mesma.</summary>
    public const string IdQueFoiEditada = "ACE22E79700B26B96DC1560B732014FD";
    public const string LidQueAbre = "180586530504742@lid";
    public const string SegredoReal = """{ "0": 115, "1": 147, "2": 213, "3": 185, "4": 77, "5": 82, "6": 253, "7": 119, "8": 46, "9": 38, "10": 168, "11": 98, "12": 178, "13": 180, "14": 89, "15": 188, "16": 124, "17": 94, "18": 172, "19": 31, "20": 227, "21": 7, "22": 66, "23": 251, "24": 201, "25": 63, "26": 178, "27": 1, "28": 42, "29": 81, "30": 124, "31": 87 }""";
    public const string IvReal = """{ "0": 197, "1": 48, "2": 95, "3": 12, "4": 10, "5": 126, "6": 86, "7": 249, "8": 50, "9": 171, "10": 39, "11": 174 }""";
    public const string CifradoReal = """{ "0": 49, "1": 145, "2": 212, "3": 96, "4": 183, "5": 16, "6": 140, "7": 160, "8": 15, "9": 34, "10": 135, "11": 205, "12": 77, "13": 220, "14": 106, "15": 199, "16": 218, "17": 104, "18": 200, "19": 44, "20": 73, "21": 99, "22": 11, "23": 49, "24": 183, "25": 102, "26": 202, "27": 180, "28": 224, "29": 124, "30": 247, "31": 195, "32": 41, "33": 30, "34": 141, "35": 56, "36": 149, "37": 169, "38": 85, "39": 223, "40": 115, "41": 8, "42": 229, "43": 177, "44": 37, "45": 109, "46": 79, "47": 33, "48": 88, "49": 161, "50": 156, "51": 36, "52": 45, "53": 222, "54": 106, "55": 4, "56": 129, "57": 42, "58": 95, "59": 116, "60": 73, "61": 86, "62": 62, "63": 92, "64": 45, "65": 78, "66": 207, "67": 127, "68": 90, "69": 192, "70": 138, "71": 141, "72": 18, "73": 156, "74": 19, "75": 77, "76": 196, "77": 70, "78": 63, "79": 44, "80": 5, "81": 6, "82": 207, "83": 8, "84": 45, "85": 87, "86": 103, "87": 27, "88": 12, "89": 62, "90": 199, "91": 225, "92": 89, "93": 149, "94": 198, "95": 113, "96": 4, "97": 72, "98": 190, "99": 63, "100": 155, "101": 0, "102": 67, "103": 13, "104": 68, "105": 48, "106": 183, "107": 156, "108": 35, "109": 172, "110": 45, "111": 160, "112": 60, "113": 131, "114": 75, "115": 61, "116": 147, "117": 57, "118": 69, "119": 41, "120": 173, "121": 209, "122": 103, "123": 0, "124": 199, "125": 241, "126": 187, "127": 247, "128": 231, "129": 194, "130": 31 }""";

    /// <summary>A original, com o `messageSecret` dentro de `messageContextInfo` — onde ele vem.</summary>
    public static string OriginalComSegredo(
        string instancia, string remoteJid, string texto, long timestamp = 1780000000) => $$"""
        {
          "event": "messages.upsert",
          "instance": "{{instancia}}",
          "data": {
            "key": { "id": "{{IdQueFoiEditada}}", "remoteJid": "{{remoteJid}}", "fromMe": false },
            "messageType": "conversation",
            "message": {
              "conversation": "{{texto}}",
              "messageContextInfo": { "messageSecret": {{SegredoReal}} }
            },
            "messageTimestamp": {{timestamp}}
          }
        }
        """;

    public static string EdicaoReal(
        string instancia, string remoteJid, string waId, long timestamp = 1780000060) => $$"""
        {
          "event": "messages.upsert",
          "instance": "{{instancia}}",
          "data": {
            "key": { "id": "{{waId}}", "remoteJid": "{{remoteJid}}", "fromMe": false },
            "messageType": "secretEncryptedMessage",
            "message": {
              "secretEncryptedMessage": {
                "encIv": {{IvReal}},
                "encPayload": {{CifradoReal}},
                "secretEncType": 2,
                "targetMessageKey": { "id": "{{IdQueFoiEditada}}", "fromMe": true, "remoteJid": "229381888831529@lid" }
              }
            },
            "messageTimestamp": {{timestamp}}
          }
        }
        """;

    /// <summary>A confirmação de entrega como a Evolution 2.3.7 MANDA: plana, com `keyId` e o
    /// `remoteJid` cru. Medida em 2026-10-09 — o `Ack` acima é a forma antiga, que o Nexora lia.</summary>
    public static string AckPlano(string instancia, string keyId, string remoteJid, string status) => $$"""
        {
          "event": "messages.update",
          "instance": "{{instancia}}",
          "data": { "keyId": "{{keyId}}", "remoteJid": "{{remoteJid}}", "fromMe": true, "status": "{{status}}" }
        }
        """;

    /// <summary>O SEGUNDO formato de template, colhido do banco: um `templateMessage` cujo
    /// conteúdo mora em `interactiveMessageTemplate.body.text`, e não em `hydratedTemplate`.
    ///
    /// A primeira versão do `ConteudoLegivel` só conhecia a forma `hydratedTemplate` — esta caía
    /// no rótulo de "não suportada" mesmo com o texto inteiro à vista.</summary>
    public const string TemplateInterativo = """
        {
          "templateMessage": {
            "templateId": "9876543210",
            "interactiveMessageTemplate": {
              "body": { "text": "Oi, Sidinaldo. Pague o valor total pela seção “Empréstimos”: https://mpago.li/1d4Y3tK" },
              "header": { "title": "Linha de Crédito" },
              "nativeFlowMessage": { "buttons": [] }
            }
          }
        }
        """;

    public static string Ack(string instancia, string waId, string status) => $$"""
        {
          "event": "messages.update",
          "instance": "{{instancia}}",
          "data": { "key": { "id": "{{waId}}" }, "status": "{{status}}" }
        }
        """;

    public static string Conexao(string instancia, string state) => $$"""
        {
          "event": "connection.update",
          "instance": "{{instancia}}",
          "data": { "state": "{{state}}" }
        }
        """;
}

/// <summary>Monta as entregas do webhook da Cloud API no formato da documentacao da Meta (INT-XX).
///
/// ⚠️ NENHUM DESTES FORMATOS FOI VISTO NUMA ENTREGA REAL: ate o primeiro numero oficial em producao,
/// nunca houve uma. Quando houver, os exemplos daqui sao trocados pelos verdadeiros.
///
/// Os espacos entre chaves seguidas sao de proposito: `}}` fecha interpolacao no `$$"""`.</summary>
public static class PayloadCloudApi
{
    /// <summary>A entrega inteira, em BYTES: e sobre eles que a Meta assina.</summary>
    public static byte[] Entrega(params string[] contas) => Encoding.UTF8.GetBytes(
        $$"""{"object":"whatsapp_business_account","entry":[{{string.Join(",", contas)}}]}""");

    /// <summary>Uma `entry`: a WABA e as mudancas dela.</summary>
    public static string Conta(string wabaId, params string[] mudancas) =>
        $$"""{"id":"{{wabaId}}","changes":[{{string.Join(",", mudancas)}}]}""";

    /// <summary>Uma mudanca `messages` do numero `pnid`, com mensagens que `de` mandou.</summary>
    public static string Recebidas(string pnid, string de, string nome, params string[] mensagens) => $$"""
        {"field":"messages","value":{"messaging_product":"whatsapp",
         "metadata":{"display_phone_number":"15550001111","phone_number_id":"{{pnid}}"},
         "contacts":[{"profile":{"name":"{{nome}}"},"wa_id":"{{de}}"}],
         "messages":[{{string.Join(",", mensagens)}}] } }
        """;

    /// <summary>Uma mudanca `messages` do numero `pnid`, com status de mensagens NOSSAS.</summary>
    public static string Status(string pnid, params string[] status) => $$"""
        {"field":"messages","value":{"messaging_product":"whatsapp",
         "metadata":{"display_phone_number":"15550001111","phone_number_id":"{{pnid}}"},
         "statuses":[{{string.Join(",", status)}}] } }
        """;

    /// <summary>`extra` entra no fim do objeto, ja com a virgula: `context`, `referral`.</summary>
    public static string Texto(string de, string id, string texto, string extra = "") => $$"""
        {"from":"{{de}}","id":"{{id}}","timestamp":"{{Agora()}}","type":"text",
         "text":{"body":"{{texto}}"} {{extra}} }
        """;

    public static string Midia(
        string de, string id, string tipo, string mediaId, string mime,
        string? legenda = null, string? arquivo = null)
    {
        var campos = "\"id\":\"" + mediaId + "\",\"mime_type\":\"" + mime + "\"";
        if (legenda != null) campos += ",\"caption\":\"" + legenda + "\"";
        if (arquivo != null) campos += ",\"filename\":\"" + arquivo + "\"";
        return DoTipo(de, id, tipo, "{" + campos + "}");
    }

    /// <summary>Uma mensagem de tipo qualquer, com o objeto do tipo como veio.</summary>
    public static string DoTipo(string de, string id, string tipo, string corpoDoTipo) => $$"""
        {"from":"{{de}}","id":"{{id}}","timestamp":"{{Agora()}}","type":"{{tipo}}",
         "{{tipo}}": {{corpoDoTipo}} }
        """;

    public static string UmStatus(
        string id, string status, string para, int? codigoErro = null, string? tituloErro = null)
    {
        var erros = "";
        if (codigoErro != null)
            erros = $$""","errors":[{"code":{{codigoErro}},"title":"{{tituloErro}}"}]""";
        return $$"""
            {"id":"{{id}}","status":"{{status}}","timestamp":"{{Agora()}}","recipient_id":"{{para}}" {{erros}} }
            """;
    }

    /// <summary>O clique num anuncio "Clique para WhatsApp", como a Cloud API o descreve.</summary>
    public static string Anuncio(string ctwaClid) => $$"""
        ,"referral":{"source_url":"https://fb.me/abc?x=1","source_id":"120210000000000999",
         "source_type":"ad","headline":"Promoção de outubro","body":"Fale com a gente",
         "media_type":"image","ctwa_clid":"{{ctwaClid}}"}
        """;

    private static long Agora() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}
