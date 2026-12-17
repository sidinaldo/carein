using CareIn.Core.Entidades;

namespace CareIn.Core.Whatsapp;

/// <summary>===================== O WHATSAPP OFICIAL FORA DO PLANO =====================
///
/// O WhatsApp oficial é recurso do plano da clínica. Fora dele, o número oficial RECEBE, mas não envia
/// nada: nem resposta, nem anexo, nem template, nem automação. O número do QR da mesma clínica
/// continua normal. Comportamento copiado do Nexora.
///
/// Uma regra, uma frase, para os três lugares que perguntam: a resposta manual (409 antes de gravar),
/// a automática (`ISaidaDaAutomatica`, "não sai") e a última barreira (o roteador: o envio não chega
/// à Meta).
/// ==================================================================================</summary>
public static class OficialForaDoPlano
{
    public const string Motivo =
        "O WhatsApp oficial não faz parte do plano desta clínica: este número só recebe mensagens.";

    /// <summary>O envio por uma conexão deste canal, numa clínica com o oficial liberado ou não.</summary>
    public static bool Bloqueia(CanalWhatsapp canal, bool oficialLiberado) =>
        canal == CanalWhatsapp.CloudApi && !oficialLiberado;
}
