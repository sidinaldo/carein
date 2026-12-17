namespace CareIn.Core.Entidades;

/// <summary>Cada mensagem trocada com o paciente, nas duas direções.
///
/// ===================== A IDEMPOTÊNCIA MORA AQUI =====================
/// `uq_mensagens_wa_id` (instance_name, wa_message_id): o mesmo webhook entregue duas vezes —
/// a Evolution reenvia até 10 vezes, a Meta reenvia o que demorou — bate no índice e não vira
/// segunda linha. A gravação é `INSERT ... ON CONFLICT DO NOTHING` (`RecepcaoMensagem`), e o
/// efeito na conversa só acontece quando a linha é NOVA.
/// ====================================================================
///
/// Copiada do Nexora sem o que era CRM (negociação, campanha, NPS, lembrete). A saída enviada pelo
/// CareIn (outbox, tentativas, template usado) entra com o envio, no bloco 5.</summary>
public class Mensagem : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConversaId { get; set; }
    public long ConexaoId { get; set; }

    /// <summary>Redundante com `Conexao.InstanceName`, de propósito: é metade da chave de
    /// deduplicação, que precisa funcionar sem join no caminho quente do webhook.</summary>
    public string InstanceName { get; set; } = null!;

    public DirecaoMensagem Direcao { get; set; }

    /// <summary>O id da mensagem no WhatsApp (`key.id` / `messages[].id`). Correlaciona o status
    /// que chega depois e é a outra metade da deduplicação.</summary>
    public string? WaMessageId { get; set; }

    public string? Texto { get; set; }

    /// <summary>O tipo do anexo anunciado. O arquivo não é baixado nesta fase: fica a legenda, o
    /// tipo e o nome, e o paciente sabe que mandou.</summary>
    public TipoMidia TipoMidia { get; set; } = TipoMidia.Nenhum;
    public string? MidiaMime { get; set; }
    public string? MidiaNome { get; set; }

    /// <summary>A mensagem que esta CITA (`stanzaId` / `context.id`).</summary>
    public string? CitadaWaId { get; set; }

    /// <summary>Status numérico: 0=erro, 1=pendente, 2=servidor, 3=entregue, 4=lido. SÓ AVANÇA —
    /// os status chegam fora de ordem, e um "entregue" atrasado não apaga um "lido".</summary>
    public short? Ack { get; set; }
    public DateTime? AckEm { get; set; }

    /// <summary>Veio do histórico do app WhatsApp Business (coexistência): conversa de antes do
    /// CareIn. Não acende espera nem conta como não lida.</summary>
    public bool Historico { get; set; }

    /// <summary>Editada no WhatsApp: o instante da edição. O texto anterior vai para `TextoOriginal`
    /// quando a edição dá para abrir (ver `EdicaoMensagem`).</summary>
    public DateTime? EditadaEm { get; set; }
    public string? TextoOriginal { get; set; }

    /// <summary>O que deu errado com esta mensagem (o motivo da Meta no status `failed`).</summary>
    public string? Erro { get; set; }

    /// <summary>A mensagem como o provedor mandou (jsonb), para auditoria e replay.</summary>
    public string? PayloadRaw { get; set; }

    /// <summary>Hora da MENSAGEM (não da gravação): a ordem da conversa bate com o celular.</summary>
    public DateTime CriadoEm { get; set; }

    /// <summary>Quando o CareIn gravou. A diferença para `CriadoEm` é o atraso da entrega.</summary>
    public DateTime GravadaEm { get; set; }

    // ==================================================================== a saída do CareIn (bloco 5)
    // O protocolo do `EnviadorMensagem`: GRAVA a linha → marca o início → chama o WhatsApp →
    // confirma (ou registra a falha). A linha que falhou FICA, com o erro: apagar esconderia da
    // recepção que o paciente não recebeu.

    /// <summary>Nulo = veio do webhook. Preenchido = o CareIn fez esta mensagem nascer.</summary>
    public OrigemMensagem? Origem { get; set; }
    /// <summary>Quem da equipe enviou (manual). Nulo na automática.</summary>
    public long? EnviadaPor { get; set; }
    /// <summary>O template usado, quando saiu como template.</summary>
    public long? ModeloId { get; set; }
    /// <summary>O envio COMEÇOU (antes de chamar o WhatsApp). Com `EnviadaEm` nulo e sem erro, a
    /// mensagem pode ter chegado sem confirmação — não se reenvia sozinha.</summary>
    public DateTime? EnvioIniciadoEm { get; set; }
    public DateTime? EnviadaEm { get; set; }
    public int Tentativas { get; set; }
    /// <summary>A automática que NÃO SAIU de propósito (opt-out, oficial fora do plano, janela
    /// fechada sem template): o motivo fica em `Erro`, e nada foi ao WhatsApp.</summary>
    public DateTime? DescartadaEm { get; set; }
}
