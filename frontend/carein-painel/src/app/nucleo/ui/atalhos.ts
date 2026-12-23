/**
 * Atalhos de teclado da recepção. Valem só com o foco fora de campos de texto e sem Ctrl/Alt/Cmd,
 * para nunca roubar o que a pessoa digita.
 */
export function teclaDeAtalho(ev: KeyboardEvent): string | null {
  if (ev.defaultPrevented || ev.ctrlKey || ev.metaKey || ev.altKey || ev.repeat) return null;
  const alvo = ev.target as HTMLElement | null;
  if (alvo && (alvo.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(alvo.tagName))) return null;
  return ev.key.length === 1 ? ev.key.toLowerCase() : ev.key;
}

/** Há janela ou painel aberto por cima da tela (marcação, ficha, menu, confirmação, ajuda)? Com ele
 *  aberto, atalho que age na tela de trás fica parado. */
export function temJanelaAberta(): boolean {
  return document.querySelector('.painel-lateral, [role=dialog], [role=alertdialog]') !== null;
}

/** A lista que aparece no "?" (a mesma para todas as telas; o que não vale numa tela não faz nada lá). */
export const LISTA_DE_ATALHOS: { tecla: string; oQue: string }[] = [
  { tecla: '/', oQue: 'Buscar (paciente, conversa ou o que a tela tiver)' },
  { tecla: 'M', oQue: 'Marcar consulta' },
  { tecla: 'C', oQue: 'Chegou: o paciente do cartão ou da consulta aberta' },
  { tecla: 'H', oQue: 'Chamar: o paciente do cartão ou da consulta aberta' },
  { tecla: '↑ ↓', oQue: 'Andar entre os cartões da Sala de espera' },
  { tecla: '?', oQue: 'Mostrar esta lista' },
  { tecla: 'Esc', oQue: 'Fechar painel ou janela' }
];
