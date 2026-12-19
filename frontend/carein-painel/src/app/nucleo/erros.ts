/** ===================== A FRASE DE ERRO DO PAINEL =====================
 *  Quando o servidor explica a recusa, vale a frase dele (`{ erro }`). Quando não explica — sem
 *  internet, servidor fora do ar, permissão negada antes de chegar à regra —, a frase diz o que
 *  falhou e o que fazer.
 *
 *  `acao` é o que a pessoa tentou, com o objeto: "criar o número", "apagar o número".
 *  ===================================================================== */
export function erroAo(e: unknown, acao: string): string {
  const r = e as { status?: number; error?: { erro?: unknown } } | null | undefined;
  const doServidor = r?.error?.erro;
  if (typeof doServidor === 'string' && doServidor.trim() !== '') return doServidor;

  const status = r?.status;
  if (status === 0) {
    // Decisão do Muse: o mais comum é o servidor não responder, não a internet da recepção.
    return `Não foi possível ${acao}: o servidor do CareIn não respondeu. Tente de novo em instantes.`;
  }
  if (status === 403) return `Você não tem permissão para ${acao}.`;
  if (status === 404) return `Não foi possível ${acao}: o item não existe mais. Atualize a página.`;
  if (status === 429) return `Muitas tentativas seguidas. Espere um pouco para ${acao}.`;
  if (status !== undefined && status >= 500) {
    return `Não foi possível ${acao} agora. Tente de novo em alguns minutos.`;
  }
  return `Não foi possível ${acao}. Tente de novo.`;
}
