namespace CareIn.Core.Entidades;

/// <summary>Um número de WhatsApp da clínica — pela Evolution (QR) ou pela Cloud API da Meta,
/// conforme o `Canal`. Copiada do Nexora; os campos de CRM (atendente, menu de triagem) ficaram lá.</summary>
public class Conexao : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }

    public string Nome { get; set; } = null!;

    /// <summary>Evolution ou Cloud API. Escolhido na criação e NUNCA trocado (ver `CanalWhatsapp`).</summary>
    public CanalWhatsapp Canal { get; set; } = CanalWhatsapp.Evolution;

    /// <summary>Chave de correlação com a Evolution, ÚNICA GLOBALMENTE (não por clínica).
    ///
    /// O webhook chega dizendo só o nome da instância, e é por aqui que se descobre a clínica — antes
    /// de qualquer consulta com filtro global, que fora de requisição autenticada voltaria vazia em
    /// silêncio. Por isso a busca por instance_name no webhook usa `IgnoreQueryFilters()`.
    ///
    /// Na Cloud API não há instância, e o nome é SINTÉTICO (`cloud-{clinica}-{id}`): a deduplicação
    /// das mensagens e o envio são chaveados por ele, igual nos dois canais.</summary>
    public string InstanceName { get; set; } = null!;

    // ===================== SÓ DA CLOUD API =====================
    // Nulos na Evolution. Na Cloud API, os quatro primeiros são obrigatórios (ck_conexoes_cloud_api)
    // — menos o app secret na conexão feita pelo botão da Meta.

    /// <summary>A conexão nasceu pelo botão "Conectar com a Meta" (cadastro incorporado), e não pelas
    /// credenciais coladas (modo avançado). Usa o app da Meta DO CAREIN: sem app secret próprio (a
    /// assinatura do webhook é conferida com o segredo do app do CareIn) e sem verify token.</summary>
    public bool ViaMeta { get; set; }

    // ===================== COEXISTÊNCIA =====================
    // O número continua no app WhatsApp Business e entra TAMBÉM na Cloud API. Só pelo botão da Meta
    // (`ck_conexoes_coexistencia`). Ver `Coexistencia` no Core.

    /// <summary>O número veio do app WhatsApp Business pelo fluxo de coexistência: o celular continua
    /// funcionando, e o que a recepção manda pelo app chega pelo webhook `smb_message_echoes`.</summary>
    public bool Coexistencia { get; set; }

    /// <summary>Quando a agenda e o histórico do app foram pedidos à Meta (`smb_app_data`). Nulo numa
    /// conexão em coexistência = pedido pendente.</summary>
    public DateTime? ImportacaoPedidaEm { get; set; }

    /// <summary>Quanto do histórico do app já chegou, de 0 a 100. Só avança.</summary>
    public short? HistoricoProgresso { get; set; }

    /// <summary>A clínica desligou o CareIn deste número do lado da Meta (`PARTNER_REMOVED`). Trava a
    /// conferência das conexões, que de outro jeito religaria a conexão sozinha.</summary>
    public DateTime? ParceiroRemovidoEm { get; set; }

    /// <summary>O id do número na Meta. É por ele que o webhook da Meta acha a conexão — e a
    /// clínica —, então é único globalmente.</summary>
    public string? PhoneNumberId { get; set; }

    /// <summary>A conta do WhatsApp Business (WABA) que contém o número. Os templates moram nela.</summary>
    public string? WabaId { get; set; }

    /// <summary>O token de acesso da Graph API, CIFRADO (`CifraSegredos`). Nunca volta para a tela.</summary>
    public string? AccessTokenCifrado { get; set; }

    /// <summary>O segredo do app da Meta, CIFRADO. Valida a assinatura `X-Hub-Signature-256` de cada
    /// webhook. Nulo na conexão `ViaMeta`, que usa o segredo do app do CareIn.</summary>
    public string? AppSecretCifrado { get; set; }

    /// <summary>O token que a Meta devolve no handshake do webhook. Não é segredo de acesso, por isso
    /// fica em claro e é único, para achar a conexão por ele. Nulo na conexão `ViaMeta`.</summary>
    public string? VerifyToken { get; set; }

    /// <summary>Quando a Meta confirmou o webhook pela última vez. Nulo = nunca.</summary>
    public DateTime? WebhookVerificadoEm { get; set; }

    // ----- a situação na Meta (ver `SituacaoNaMeta`). Nulas até a primeira leitura ou evento.
    public QualidadeMeta? Qualidade { get; set; }

    /// <summary>O limite de envio como a Meta manda (`TIER_1K`…). Texto livre: o formato já mudou.</summary>
    public string? LimiteEnvio { get; set; }

    public StatusWaba? StatusWaba { get; set; }
    public DateTime? SinalizadoEm { get; set; }

    /// <summary>Por que a conta está restrita ou desativada, já em português.</summary>
    public string? MotivoRestricao { get; set; }

    public DateTime? QualidadeAtualizadaEm { get; set; }

    /// <summary>Quando o dono foi avisado de um evento crítico desta conexão (segura o próximo aviso).</summary>
    public DateTime? CriticoAvisadoEm { get; set; }

    /// <summary>Número real conectado, canonicalizado com DDI e só dígitos (5584988887777).</summary>
    public string? Numero { get; set; }

    /// <summary>O número anterior, quando a clínica pareia um chip diferente. O webhook é assíncrono e
    /// não há ninguém para confirmar: grava o novo, guarda o antigo aqui, e a tela avisa depois.</summary>
    public string? NumeroAnterior { get; set; }

    public string? PerfilNome { get; set; }
    public string? PerfilFotoUrl { get; set; }

    public StatusConexao Status { get; set; } = StatusConexao.NaoCriada;
    public DateTime? StatusEm { get; set; }

    /// <summary>Quando o provedor foi perguntado (ou avisou) pela última vez, qualquer que seja a
    /// resposta. É a "última verificação" que a tela mostra.</summary>
    public DateTime? ConferidoEm { get; set; }

    /// <summary>O que a última conferência achou de errado na conexão (ex.: a chave não vale mais), em
    /// linguagem da clínica. Nulo = nada. Gravado para todas as telas dizerem o mesmo.</summary>
    public string? ProblemaConferencia { get; set; }
    public DateTime? ConectadoEm { get; set; }
    public DateTime? DesconectadoEm { get; set; }

    /// <summary>Quantas mensagens chegaram pela Evolution só com o LID do remetente, sem o telefone,
    /// e foram ignoradas (decisão do Muse, Fase 1: ignorar com log e CONTAR, para revisitar se aparecer
    /// em clínica real). O operador vê o número; a última ocorrência fica em `MensagemSoLidEm`.</summary>
    public int MensagensSoLid { get; set; }
    public DateTime? MensagemSoLidEm { get; set; }

    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}
