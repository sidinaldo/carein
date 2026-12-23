using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Evolution;
using CareIn.Infra.Persistencia;

namespace CareIn.Infra.Whatsapp;

/// <summary>===================== UM CONTRATO, DOIS CANAIS (INT-XX) =====================
///
/// Todo o sistema fala com o WhatsApp por `IClienteWhatsApp`, sempre pelo `instanceName` da
/// conexao: o envio (`EnviadorMensagem`), os motores de lembrete e confirmação, o verificador de 5 minutos.
/// Este roteador fica atras do contrato e escolhe o canal pela conexao — e nenhum deles precisa
/// saber que existe mais de um.
///
/// A conexao e achada pelo `instance_name`, que e unico globalmente (na Cloud API ele e sintetico,
/// `cloud-{clinica}-{id}`). SEM TENANT NO CONTEXTO, de proposito: quem chama pode ser o webhook ou um
/// job, e a propria chave ja identifica a clínica.
///
/// Instancia que nao esta no banco segue para a Evolution, como sempre foi — e o caso da conexao
/// recem-criada antes do primeiro save, e o de quem chama com um nome antigo.
/// ================================================================================</summary>
public class RoteadorWhatsApp(
    CareInDbContext db,
    ClienteEvolution evolution,
    IClienteCloudApi cloud,
    CifraSegredos cifra,
    IDireitoWhatsappOficial direitos) : IClienteWhatsApp
{
    private sealed record RotaCloud(
        long ClinicaId, string PhoneNumberId, string WabaId, string Token, bool Travada);

    /// <summary>A ULTIMA BARREIRA do oficial fora do plano (ver `OficialForaDoPlano`): a resposta
    /// manual e a automatica ja recusam antes, e isto pega o caminho que escapar — o agradecimento
    /// de um motor, ou um envio novo que ainda nao pergunta. A mensagem fica como falha, com o motivo,
    /// e nada chega a Meta. So nos ENVIOS: status, midia recebida e o resto continuam.
    ///
    /// O direito ao vivo, perguntado SÓ AQUI — no envio pelo número oficial, e não em toda rota da
    /// Cloud API. Sem tenant no contexto (webhook, job): a clínica vem da conexão.</summary>
    private async Task ExigirOficialNoPlanoAsync(RotaCloud rota, CancellationToken ct)
    {
        var liberado = await direitos.LiberadoAsync(rota.ClinicaId, ct);
        if (OficialForaDoPlano.Bloqueia(CanalWhatsapp.CloudApi, liberado))
            throw new IntegracaoWhatsAppException(OficialForaDoPlano.Motivo);
    }

    /// <summary>A rota da Cloud API, ou nulo quando a conexao e da Evolution.</summary>
    private async Task<RotaCloud?> CloudAsync(string instanceName, CancellationToken ct)
    {
        var conexao = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.InstanceName == instanceName)
            .Select(c => new
            {
                c.ClinicaId, c.Canal, c.PhoneNumberId, c.WabaId, c.AccessTokenCifrado,
                c.StatusWaba, c.ParceiroRemovidoEm
            })
            .FirstOrDefaultAsync(ct);

        if (conexao == null || conexao.Canal != CanalWhatsapp.CloudApi) return null;

        // O token que nao abre (chave trocada, valor corrompido) e FALHA DE INTEGRACAO, com frase
        // (BUG-XX): como `CryptographicException` ele saia como 500 no painel, e o envio gravava
        // "Segredo em formato desconhecido." no erro da mensagem.
        string token;
        try
        {
            token = cifra.Decifrar(conexao.AccessTokenCifrado ?? "", FinalidadeSegredo.AccessToken);
        }
        catch (CryptographicException ex)
        {
            throw new IntegracaoWhatsAppException(
                "O token da Meta deste número não pode ser lido. Próximo passo: abra Detalhes do número e cole o token de novo em Configuração avançada.", ex);
        }
        return new RotaCloud(
            conexao.ClinicaId, conexao.PhoneNumberId!, conexao.WabaId!, token,
            conexao.StatusWaba == StatusWaba.Banida || conexao.ParceiroRemovidoEm != null);
    }

    /// <summary>===================== PARA QUEM A CLOUD API ENVIA =====================
    ///
    /// No Nexora, o `wa_id` que a Meta mandou na última mensagem do contato (o número que ela
    /// reconhece, com ou sem o nono dígito); sem ele, o telefone. Aqui ainda não há paciente nem
    /// conversa (blocos 3 e 5): por enquanto, o telefone canonicalizado. O `wa_id` entra junto com a
    /// conversa do paciente, achado DENTRO DA CLÍNICA DA CONEXÃO.
    /// ================================================================================</summary>
#pragma warning disable CA1822, IDE0060 // vira consulta ao banco quando a conversa do paciente existir
    private Task<string> ParaAsync(RotaCloud rota, string telefone, CancellationToken ct) =>
        Task.FromResult(CanonicalizadorTelefone.Canonicalizar(telefone));
#pragma warning restore CA1822, IDE0060

    /// <summary>===================== FORA DA LISTA, NA OUTRA FORMA (BUG-XX) =====================
    /// O número de TESTE da Meta só envia para os telefones da lista de destinatários do app, e
    /// confere na forma EXATA cadastrada lá — com o 9. O destino é o `wa_id` que a própria Meta manda
    /// no webhook, e para celular antigo ele vem sem o 9: a Meta recusava com 131030 um telefone que
    /// estava na lista.
    ///
    /// Recusado com 131030, tenta UMA vez a outra forma do mesmo número (com ou sem o 9). É seguro:
    /// com 131030 nada saiu, então não há mensagem duplicada. Em produção, sem lista, isso nunca
    /// acontece, e o destino continua sendo o `wa_id`.
    /// ==============================================================================</summary>
    private static async Task<string> OuNaOutraFormaAsync(string para, Func<string, Task<string>> enviar)
    {
        try
        {
            return await enviar(para);
        }
        catch (IntegracaoWhatsAppException ex) when (ex.CodigoMeta == 131030)
        {
            var outra = CanonicalizadorTelefone.Variantes(para).FirstOrDefault(v => v != para);
            if (outra == null) throw;
            return await enviar(outra);
        }
    }

    // ==================================================================== mensagens
    public async Task<string> EnviarTextoAsync(
        string instanceName, string telefone, string texto, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) return await evolution.EnviarTextoAsync(instanceName, telefone, texto, ct);
        await ExigirOficialNoPlanoAsync(rota, ct);

        var para = await ParaAsync(rota, telefone, ct);
        return await OuNaOutraFormaAsync(para,
            p => cloud.EnviarTextoAsync(rota.PhoneNumberId, rota.Token, p, texto, ct));
    }

    public async Task<string> EnviarMidiaAsync(
        string instanceName, string telefone, string base64, string mediatype, string mimeType,
        string fileName, string? legenda, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null)
            return await evolution.EnviarMidiaAsync(
                instanceName, telefone, base64, mediatype, mimeType, fileName, legenda, ct);
        await ExigirOficialNoPlanoAsync(rota, ct);

        // O `mediatype` da Evolution (`image`, `document`, `video`) e o mesmo nome de tipo da Meta.
        var para = await ParaAsync(rota, telefone, ct);
        return await OuNaOutraFormaAsync(para, p => cloud.EnviarMidiaAsync(
            rota.PhoneNumberId, rota.Token, p, Convert.FromBase64String(base64), mimeType, mediatype,
            fileName, legenda, ct));
    }

    public async Task<string> EnviarAudioAsync(
        string instanceName, string telefone, string base64, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) return await evolution.EnviarAudioAsync(instanceName, telefone, base64, ct);
        await ExigirOficialNoPlanoAsync(rota, ct);

        // A nota de voz ja sai do painel em OGG/Opus (`AudioOpus`), que e o formato que a Meta
        // mostra como audio gravado — e nao como arquivo anexo.
        var para = await ParaAsync(rota, telefone, ct);
        return await OuNaOutraFormaAsync(para, p => cloud.EnviarMidiaAsync(
            rota.PhoneNumberId, rota.Token, p, Convert.FromBase64String(base64), "audio/ogg", "audio",
            null, null, ct));
    }

    public async Task<string> EnviarModeloAsync(
        string instanceName, string telefone, ModeloParaEnvio modelo, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) return await evolution.EnviarModeloAsync(instanceName, telefone, modelo, ct);
        await ExigirOficialNoPlanoAsync(rota, ct);

        var para = await ParaAsync(rota, telefone, ct);
        return await OuNaOutraFormaAsync(para, p => cloud.EnviarModeloAsync(
            rota.PhoneNumberId, rota.Token, p, modelo.Nome, modelo.Idioma, modelo.Parametros, ct));
    }

    /// <summary>Sem `ExigirOficialNoPlanoAsync`: marcar como lida nao e envio, e o numero fora do plano
    /// continua recebendo — e lendo.</summary>
    public async Task MarcarComoLidaAsync(string instanceName, string waMessageId, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null)
        {
            await evolution.MarcarComoLidaAsync(instanceName, waMessageId, ct);
            return;
        }
        await cloud.MarcarComoLidaAsync(rota.PhoneNumberId, rota.Token, waMessageId, ct);
    }

    public async Task<MidiaRecebida?> ObterMidiaAsync(
        string instanceName, string waMessageId, string mensagemJson, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) return await evolution.ObterMidiaAsync(instanceName, waMessageId, mensagemJson, ct);

        // Na API oficial, `mensagemJson` é a mensagem do webhook: o anexo é `{tipo}.id`. Receber não é
        // enviar: o oficial fora do plano baixa o que o paciente mandou do mesmo jeito.
        var mediaId = IdDaMidiaCloud(mensagemJson)
            ?? throw new IntegracaoWhatsAppException("A mensagem da Meta não traz o id do anexo.");
        return await cloud.BaixarMidiaAsync(mediaId, rota.Token, ct);
    }

    // ==================================================================== a conexao
    public async Task<string> StatusInstanciaAsync(string instanceName, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) return await evolution.StatusInstanciaAsync(instanceName, ct);

        // ⚠️ CONTA DESATIVADA PELA META (INT-XX): fechado, sem perguntar. A Meta continua respondendo
        // pelo numero, e a resposta religaria a conexao a cada 5 minutos — com a conta sem poder
        // enviar nada. Quem tira isto e a reativacao da Meta (ver `SituacaoNaMeta.AplicarConta`).
        // COEX-XX: o mesmo para o CareIn desligado do numero pela clínica (`PARTNER_REMOVED`) — quem
        // tira e o "Reconectar com a Meta".
        if (rota.Travada) return "close";
        return await cloud.EstadoAsync(rota.PhoneNumberId, rota.Token, ct);
    }

    /// <summary>Na API oficial, NULO: a Meta não deixa perguntar antes — quem não tem
    /// WhatsApp volta pelo status `failed` (131026), e não é cobrado. Só a Evolution responde.
    ///
    /// ⚠️ PELO CANAL, E NÃO PELA `CloudAsync`: aquela abre o token, e um token ilegível lançaria aqui
    /// — num método que promete nunca lançar e que, no oficial, nem precisa do token.</summary>
    public async Task<bool?> TemWhatsappAsync(string instanceName, string telefone, CancellationToken ct)
    {
        var canal = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.InstanceName == instanceName)
            .Select(c => (CanalWhatsapp?)c.Canal)
            .FirstOrDefaultAsync(ct);

        if (canal == CanalWhatsapp.CloudApi) return null;
        return await evolution.TemWhatsappAsync(instanceName, telefone, ct);
    }

    public async Task<DetalhesInstancia?> ObterDetalhesInstanciaAsync(string instanceName, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) return await evolution.ObterDetalhesInstanciaAsync(instanceName, ct);

        // O numero e o nome verificado sao o equivalente do `ownerJid` e do perfil: e o que a
        // conferencia usa para preencher `conexoes.numero` e o nome que a tela mostra.
        try
        {
            var numero = await cloud.LerNumeroAsync(rota.PhoneNumberId, rota.Token, ct);
            return new DetalhesInstancia(numero.Numero, numero.NomeVerificado, null, "open");
        }
        catch (IntegracaoWhatsAppException)
        {
            return null;
        }
    }

    /// <summary>A Cloud API nao tem QR nem pareamento: o numero e conectado na Meta. O
    /// `ServicoConexoes` ja recusa antes; esta e a rede de seguranca.</summary>
    public async Task<RespostaQr> ConectarInstanciaAsync(
        string instanceName, string? numeroPareamento, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) return await evolution.ConectarInstanciaAsync(instanceName, numeroPareamento, ct);
        throw SemQr();
    }

    public async Task DesconectarInstanciaAsync(string instanceName, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null)
        {
            await evolution.DesconectarInstanciaAsync(instanceName, ct);
            return;
        }
        throw SemQr();
    }

    /// <summary>Na Cloud API nao ha instancia para apagar: o numero continua na conta da Meta do
    /// cliente, e e la que ele o remove se quiser.</summary>
    public async Task RemoverInstanciaAsync(string instanceName, CancellationToken ct)
    {
        var rota = await CloudAsync(instanceName, ct);
        if (rota == null) await evolution.RemoverInstanciaAsync(instanceName, ct);
    }

    private static RegraDeNegocioException SemQr() =>
        new("O WhatsApp oficial não usa QR Code: o número é conectado na conta da Meta.", conflito: true);

    /// <summary>A midia recebida pela Cloud API nao passa por aqui: o processador do webhook dela
    /// baixa pelo id que a Meta mandou. Chegar aqui e engano de quem chamou.</summary>
    internal static string? IdDaMidiaCloud(string mensagemJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(mensagemJson);
            var raiz = doc.RootElement;
            if (!raiz.TryGetProperty("type", out var tipo) || tipo.ValueKind != System.Text.Json.JsonValueKind.String)
                return null;
            return raiz.TryGetProperty(tipo.GetString()!, out var no)
                && no.ValueKind == System.Text.Json.JsonValueKind.Object
                && no.TryGetProperty("id", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String
                ? id.GetString()
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
