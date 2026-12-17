using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;

namespace CareIn.Tests.Unidade.Whatsapp;

/// <summary>===================== COEX-XX — AS PARTES PURAS DA COEXISTENCIA =====================
///
/// O app WhatsApp Business ao lado da Cloud API: a leitura dos tres webhooks novos, o
/// `PARTNER_REMOVED`, o sentido de uma mensagem do historico e os textos prontos para a tela.
///
/// ⚠️ OS FORMATOS SAO OS DA DOCUMENTACAO DA META, sem uma entrega real vista ainda. Estes testes
/// prendem o que o leitor aceita — e que o torto vira lista vazia, e nao excecao.
/// ==============================================================================================</summary>
public class CoexistenciaTests
{
    private const string Pnid = "1090000000001";
    private const string Empresa = "5584988880000";

    private static string Mudanca(string campo, string valor) =>
        "{\"field\":\"" + campo + "\",\"value\":" + valor + "}";

    private static string Metadata =>
        "\"messaging_product\":\"whatsapp\",\"metadata\":{\"display_phone_number\":\"" + Empresa
        + "\",\"phone_number_id\":\"" + Pnid + "\"}";

    // ==================================================================== os ecos
    [Fact]
    public void O_ECO_TRAZ_O_CLIENTE_NO_TO_E_PULA_O_QUE_NAO_TEM_DESTINO()
    {
        var json = Mudanca("smb_message_echoes", "{" + Metadata + ",\"message_echoes\":["
            + "{\"from\":\"" + Empresa + "\",\"to\":\"5584977776666\",\"id\":\"wamid.E1\",\"timestamp\":\"1786000000\","
            + "\"type\":\"text\",\"text\":{\"body\":\"Bom dia, seu pedido saiu\"}},"
            + "{\"from\":\"" + Empresa + "\",\"to\":\"5584977776666\",\"id\":\"wamid.E2\",\"timestamp\":\"1786000001\","
            + "\"type\":\"image\",\"image\":{\"id\":\"MID-1\",\"caption\":\"o comprovante\"}},"
            + "{\"from\":\"" + Empresa + "\",\"id\":\"wamid.E3\",\"type\":\"text\",\"text\":{\"body\":\"sem destino\"}}]}");

        var ecos = LeitorEventoCloudApi.LerEcos(json);

        Assert.Equal(2, ecos.Count);
        Assert.Equal("5584977776666", ecos[0].Para);
        Assert.Equal("Bom dia, seu pedido saiu", ecos[0].Mensagem.Texto);
        Assert.Equal("MID-1", ecos[1].Mensagem.MidiaId);
        Assert.Equal("o comprovante", ecos[1].Mensagem.Texto);
    }

    [Theory]
    [InlineData("nao e json")]
    [InlineData("{\"field\":\"smb_message_echoes\"}")]
    [InlineData("{\"field\":\"smb_message_echoes\",\"value\":{\"message_echoes\":\"x\"}}")]
    public void ENTREGA_TORTA_VIRA_LISTA_VAZIA(string json)
    {
        Assert.Empty(LeitorEventoCloudApi.LerEcos(json));
        Assert.Empty(LeitorEventoCloudApi.LerHistorico(json));
        Assert.Empty(LeitorEventoCloudApi.LerAgenda(json));
    }

    /// <summary>O `phone_number_id` dos tres campos novos mora em `value.metadata`, como no `messages`:
    /// e por ele que a fila acha a conexao.</summary>
    [Fact]
    public void OS_TRES_CAMPOS_NOVOS_ACHAM_O_NUMERO_PELA_METADATA()
    {
        var corpo = System.Text.Encoding.UTF8.GetBytes(
            "{\"object\":\"whatsapp_business_account\",\"entry\":[{\"id\":\"2090000000001\",\"changes\":["
            + Mudanca("smb_message_echoes", "{" + Metadata + ",\"message_echoes\":[]}") + ","
            + Mudanca("history", "{" + Metadata + ",\"history\":[]}") + ","
            + Mudanca("smb_app_state_sync", "{" + Metadata + ",\"state_sync\":[]}") + "]}]}");

        var mudancas = LeitorEventoCloudApi.Mudancas(corpo);

        Assert.Equal(3, mudancas.Count);
        Assert.All(mudancas, m => Assert.Equal(Pnid, m.PhoneNumberId));
    }

    // ==================================================================== o historico
    [Fact]
    public void O_HISTORICO_ABRE_EM_PEDACOS_CONVERSAS_E_PROGRESSO()
    {
        var json = Mudanca("history", "{" + Metadata + ",\"history\":[{"
            + "\"metadata\":{\"phase\":1,\"chunk_order\":\"2\",\"progress\":\"37\"},"
            + "\"threads\":[{\"id\":\"5584977776666\",\"messages\":["
            + "{\"from\":\"5584977776666\",\"id\":\"wamid.H1\",\"timestamp\":\"1780000000\",\"type\":\"text\",\"text\":{\"body\":\"oi\"},"
            + "\"history_context\":{\"status\":\"READ\"}},"
            + "{\"from\":\"" + Empresa + "\",\"id\":\"wamid.H2\",\"timestamp\":\"1780000060\",\"type\":\"text\",\"text\":{\"body\":\"ola\"}},"
            + "{\"from\":\"5584977776666\",\"timestamp\":\"1780000070\",\"type\":\"text\",\"text\":{\"body\":\"sem id\"}}]}]}]}");

        var pedaco = Assert.Single(LeitorEventoCloudApi.LerHistorico(json));

        Assert.Equal(1, pedaco.Fase);
        Assert.Equal(2, pedaco.Ordem);
        Assert.Equal(37, pedaco.Progresso);
        var conversa = Assert.Single(pedaco.Conversas);
        Assert.Equal("5584977776666", conversa.Cliente);
        Assert.Equal(["wamid.H1", "wamid.H2"], conversa.Mensagens.Select(m => m.Id));
        Assert.Empty(pedaco.Erros);
    }

    /// <summary>A data vale em texto, como a Meta manda, ou em número. Sem data, a mensagem fica com o
    /// marco zero — e o processador a pula (ver `CoexistenciaWebhookDbTests`).</summary>
    [Fact]
    public void A_DATA_DO_HISTORICO_VALE_EM_TEXTO_OU_NUMERO()
    {
        var json = Mudanca("history", "{" + Metadata + ",\"history\":[{\"threads\":[{\"id\":\"5584977776666\",\"messages\":["
            + "{\"from\":\"5584977776666\",\"id\":\"wamid.N1\",\"timestamp\":1780000000,\"type\":\"text\",\"text\":{\"body\":\"oi\"}},"
            + "{\"from\":\"5584977776666\",\"id\":\"wamid.N2\",\"type\":\"text\",\"text\":{\"body\":\"sem data\"}}]}]}]}");

        var mensagens = Assert.Single(Assert.Single(LeitorEventoCloudApi.LerHistorico(json)).Conversas).Mensagens;

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1780000000).UtcDateTime, mensagens[0].Quando);
        Assert.Equal(DateTime.UnixEpoch, mensagens[1].Quando);
    }

    [Fact]
    public void O_HISTORICO_RECUSADO_VEM_COMO_ERRO_E_NAO_COMO_CONVERSA()
    {
        var json = Mudanca("history", "{" + Metadata + ",\"history\":[{\"errors\":[{\"code\":2593109,"
            + "\"title\":\"History sync is turned off by the business from the WhatsApp Business App\"}]}]}");

        var pedaco = Assert.Single(LeitorEventoCloudApi.LerHistorico(json));

        Assert.Empty(pedaco.Conversas);
        var erro = Assert.Single(pedaco.Erros);
        Assert.Equal("2593109", erro.Codigo);   // o código que o processador (bloco 3) trata como "histórico recusado"
    }

    // ==================================================================== a agenda
    [Fact]
    public void A_AGENDA_TRAZ_TELEFONE_NOME_E_A_REMOCAO()
    {
        var json = Mudanca("smb_app_state_sync", "{" + Metadata + ",\"state_sync\":["
            + "{\"type\":\"contact\",\"action\":\"add\",\"contact\":{\"full_name\":\"João Silva\",\"first_name\":\"João\",\"phone_number\":\"5584977776666\"}},"
            + "{\"type\":\"contact\",\"action\":\"remove\",\"contact\":{\"phone_number\":\"5584955554444\"}},"
            + "{\"type\":\"contact\",\"action\":\"add\",\"contact\":{\"first_name\":\"Ana\",\"phone_number\":\"5584911112222\"}},"
            + "{\"type\":\"contact\",\"action\":\"add\",\"contact\":{\"full_name\":\"Sem telefone\"}},"
            + "{\"type\":\"label\",\"action\":\"add\",\"contact\":{\"phone_number\":\"5584900000000\"}}]}");

        var agenda = LeitorEventoCloudApi.LerAgenda(json);

        Assert.Equal(3, agenda.Count);
        Assert.Equal(new ContatoDaAgenda("5584977776666", "João Silva", false), agenda[0]);
        Assert.True(agenda[1].Remover);
        Assert.Equal("Ana", agenda[2].Nome);
    }

    // ==================================================================== o parceiro removido
    [Fact]
    public void O_PARCEIRO_REMOVIDO_DESCONECTA_SEM_BANIR_E_TRAVA_A_CONEXAO()
    {
        var aviso = LeitorEventoCloudApi.LerConta(Mudanca("account_update",
            "{\"event\":\"PARTNER_REMOVED\",\"phone_number\":\"5584988880000\","
          + "\"waba_info\":{\"waba_id\":\"2090000000001\",\"partner_app_id\":989055616990821}}"))!;

        Assert.Equal("5584988880000", aviso.Numero);
        Assert.Equal("989055616990821", aviso.AppParceiro);

        var mudanca = SituacaoNaMeta.Conta(aviso)!;
        Assert.True(mudanca.Desconectar);
        Assert.False(mudanca.Banir);
        Assert.Equal(SeveridadeEvento.Critico, mudanca.Evento.Severidade);

        var agora = new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);
        var conexao = new Conexao { Status = StatusConexao.Conectado };
        Assert.True(SituacaoNaMeta.AplicarConta(conexao, mudanca, agora));
        Assert.Equal(StatusConexao.Desconectado, conexao.Status);
        Assert.Equal(agora, conexao.ParceiroRemovidoEm);
        Assert.Null(conexao.StatusWaba);
    }

    // ==================================================================== as regras puras
    [Theory]
    [InlineData("5584988880000", "5584988880000", true)]
    // A Meta pode mandar sem o nono digito.
    [InlineData("558488880000", "5584988880000", true)]
    [InlineData("5584977776666", "5584988880000", false)]
    [InlineData("5584988880000", null, false)]
    public void O_SENTIDO_DA_MENSAGEM_DO_HISTORICO_SAI_DO_FROM(string de, string? numero, bool saida)
    {
        Assert.Equal(saida, Coexistencia.SaidaDaClinica(de, numero));
    }

    [Theory]
    [InlineData("text", "oi", false, "oi")]
    [InlineData("image", "a legenda", true, "a legenda")]
    [InlineData("image", null, true, "[Foto do histórico do app — veja no celular]")]
    [InlineData("audio", null, true, "[Áudio do histórico do app — veja no celular]")]
    public void A_MIDIA_DO_HISTORICO_NAO_E_BAIXADA_FICA_A_LEGENDA_OU_O_ROTULO(
        string tipo, string? texto, bool temMidia, string esperado)
    {
        Assert.Equal(esperado, Coexistencia.TextoDoHistorico(tipo, texto, temMidia));
    }

    [Fact]
    public void O_ROTULO_DA_IMPORTACAO_SEGUE_O_PEDIDO_E_O_PROGRESSO()
    {
        var pedido = new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);

        Assert.Null(Coexistencia.RotuloDaImportacao(false, pedido, 50));
        Assert.Equal("Importação do app pendente", Coexistencia.RotuloDaImportacao(true, null, null));
        Assert.Equal("Aguardando o histórico do app", Coexistencia.RotuloDaImportacao(true, pedido, null));
        Assert.Equal("Importando o histórico do app (37%)", Coexistencia.RotuloDaImportacao(true, pedido, 37));
        Assert.Equal("Histórico do app importado", Coexistencia.RotuloDaImportacao(true, pedido, 100));
    }

    [Fact]
    public void O_PEDIDO_SO_VALE_ATE_24H_DEPOIS_DA_CONEXAO()
    {
        var conectado = new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(Coexistencia.DentroDoPrazo(conectado, conectado.AddHours(24)));
        Assert.False(Coexistencia.DentroDoPrazo(conectado, conectado.AddHours(24).AddMinutes(1)));
    }
}
