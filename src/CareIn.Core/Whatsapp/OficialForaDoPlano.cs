using CareIn.Core.Entidades;

namespace CareIn.Core.Whatsapp;

/// <summary>===================== O WHATSAPP OFICIAL FORA DO PLANO =====================
///
/// O WhatsApp oficial é recurso liberado por clínica (pelo operador; depois, pelo plano). Fora dele, o número oficial RECEBE, mas não envia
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

/// <summary>Se a clínica tem o WhatsApp oficial liberado, perguntado AO VIVO e só no envio pelo número
/// oficial. Sem clínica no contexto (webhook, job): quem chama passa a clínica da conexão.
///
/// Hoje, a chave da clínica que só o operador liga (`DireitoWhatsappOficialDaClinica`); com plano
/// comercial, derivada dele.</summary>
public interface IDireitoWhatsappOficial
{
    Task<bool> LiberadoAsync(long clinicaId, CancellationToken ct);
}
