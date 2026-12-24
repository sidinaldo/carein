import { Component, computed, input } from '@angular/core';

/** O nome de cada situação da consulta, como a recepção lê. */
export const ROTULOS_SITUACAO: Record<string, string> = {
  agendada: 'Agendada', confirmada: 'Confirmada', cancelada: 'Cancelada', remarcada: 'Remarcada', faltou: 'Faltou',
  atendida: 'Atendida', solicitada: 'Pedido online', aguardando: 'Na sala de espera', em_atendimento: 'Em atendimento',
  // situações da fila do dia (o servidor decide; aqui só o nome)
  sem_registro: 'Falta registrar', nao_respondeu: 'Não respondeu', sem_lembrete: 'Sem lembrete', aguardando_aprovacao: 'Pedido online',
  aguardando_lembrete: 'Lembrete ainda vai sair', confirmou: 'Confirmou', cancelou: 'Cancelou', remarcou: 'Remarcou',
  chegou: 'Na sala de espera', atrasado: 'Atrasado', espera_longa: 'Espera longa',
  // prontuário e cadastro
  rascunho: 'Rascunho', assinado: 'Assinado', desativado: 'Desativado', sem_mensagem: 'Não quer mensagem',
  // conversas: a conversa e a mensagem que saiu
  aguardando_resposta: 'Aguardando resposta',
  enviando: 'Enviando…', enviada: 'Enviada', entregue: 'Entregue', lida: 'Lida',
  falhou: 'Não enviada', incerta: 'Sem confirmação', nao_saiu: 'Não saiu',
  // cadastro, equipe e primeiros passos
  ativo: 'Ativo', convite_pendente: 'Convite enviado', convite_expirado: 'Convite vencido', feito: 'Feito', falta: 'Falta'
};
export function rotuloSituacao(estado: string) { return ROTULOS_SITUACAO[estado] ?? estado; }

/** Plural do nome para contagens ("5 atendidas", "2 faltas"); o que não muda fica igual. */
const PLURAIS_SITUACAO: Record<string, string> = {
  agendada: 'Agendadas', confirmada: 'Confirmadas', cancelada: 'Canceladas', remarcada: 'Remarcadas', faltou: 'Faltas',
  atendida: 'Atendidas', solicitada: 'Pedidos online', aguardando_aprovacao: 'Pedidos online', atrasado: 'Atrasados',
  confirmou: 'Confirmaram', cancelou: 'Cancelaram', remarcou: 'Remarcaram', nao_respondeu: 'Não responderam'
};
/** "1 Atendida", "5 Atendidas": a contagem com o nome no número certo. */
export function contagemSituacao(n: number, estado: string) {
  return `${n} ${n === 1 ? rotuloSituacao(estado) : (PLURAIS_SITUACAO[estado] ?? rotuloSituacao(estado))}`;
}

/** O ícone de cada situação (traço 24×24). A situação nunca aparece só por cor: sempre ícone e,
 *  fora do modo `so-icone`, texto. */
const ICONES: Record<string, string> = {
  agendada: 'M7 3v3M17 3v3M4 9h16M5 5h14a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1Z',
  confirmada: 'M5 12.5l4.5 4.5L19 7.5',
  solicitada: 'M12 7v5l3 2M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Z',
  aguardando: 'M7 3h10M7 21h10M8 3c0 5 8 5 8 9s-8 4-8 9M16 3c0 5-8 5-8 9s8 4 8 9',
  em_atendimento: 'M3 12h4l2.5-6 5 12L17 12h4',
  atendida: 'M2.5 12.5 7 17l9.5-9.5M11.5 16.5l1 .5L22 7.5',
  faltou: 'M6 6l12 12M18 6 6 18',
  cancelada: 'M5 5l14 14M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Z',
  remarcada: 'M4 12a8 8 0 0 1 14-5.3M20 4v4h-4M20 12a8 8 0 0 1-14 5.3M4 20v-4h4',
  nao_respondeu: 'M4 5h16v11H9l-5 4V5ZM12 8v3M12 13.5h.01',
  sem_lembrete: 'M6 16V11a6 6 0 0 1 12 0v5l1.5 2h-15L6 16ZM10 20.5a2 2 0 0 0 4 0M3 3l18 18',
  aguardando_lembrete: 'M6 16V11a6 6 0 0 1 12 0v5l1.5 2h-15L6 16ZM10 20.5a2 2 0 0 0 4 0',
  atrasado: 'M12 3 2 20h20L12 3ZM12 10v4M12 17h.01',
  espera_longa: 'M12 3 2 20h20L12 3ZM12 10v4M12 17h.01'
};
// Mesmos desenhos para os nomes da fila que equivalem a um da consulta.
ICONES['aguardando_aprovacao'] = ICONES['solicitada'];
ICONES['sem_registro'] = ICONES['nao_respondeu'].replace('M4 5h16v11H9l-5 4V5Z', 'M6 4h12v16H6V4Z');
ICONES['confirmou'] = ICONES['confirmada'];
ICONES['cancelou'] = ICONES['cancelada'];
ICONES['remarcou'] = ICONES['remarcada'];
ICONES['chegou'] = ICONES['aguardando'];
ICONES['rascunho'] = 'M4 20h4L19 9l-4-4L4 16v4ZM13.5 6.5l4 4';
ICONES['assinado'] = ICONES['confirmada'];
ICONES['desativado'] = 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18ZM5.6 5.6l12.8 12.8';
ICONES['sem_mensagem'] = 'M4 5h16v11H9l-5 4V5ZM3 3l18 18';
ICONES['aguardando_resposta'] = ICONES['nao_respondeu'];
ICONES['enviando'] = ICONES['solicitada'];
ICONES['enviada'] = 'M5 12.5l4.5 4.5L19 7.5';
ICONES['entregue'] = ICONES['atendida'];
ICONES['lida'] = ICONES['atendida'];
ICONES['falhou'] = ICONES['atrasado'];
ICONES['nao_saiu'] = ICONES['atrasado'];
ICONES['ativo'] = ICONES['confirmada'];
ICONES['feito'] = ICONES['confirmada'];
ICONES['falta'] = 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Z';
ICONES['convite_pendente'] = 'M4 6h16v12H4V6ZM4 7l8 6 8-6';
ICONES['convite_expirado'] = ICONES['atrasado'];
// Tom decidido pelo servidor (WhatsApp, Meta, templates): o texto vem pronto em [texto].
ICONES['tom_ok'] = ICONES['confirmada'];
ICONES['tom_atencao'] = ICONES['atrasado'];
ICONES['tom_perigo'] = 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18ZM9 9l6 6M15 9l-6 6';
ICONES['tom_info'] = ICONES['solicitada'];
ICONES['tom_neutro'] = ICONES['falta'];
ICONES['incerta'] = 'M9.5 9a2.5 2.5 0 1 1 3.5 2.3c-.6.3-1 .9-1 1.6V14M12 17h.01M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18Z';

/** A situação da consulta, igual em toda tela: ícone + texto na cor de significado (styles.css,
 *  seção SITUAÇÃO). `modo="so-icone"` para card curto: o texto vai para o leitor de tela. */
@Component({
  selector: 'app-situacao',
  template: `<span class="pilula-situacao" [class.so-icone]="modo() === 'so-icone'" [class.texto]="modo() === 'texto'" [attr.data-estado]="estado()">
    <svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      <path [attr.d]="icone()" /></svg>
    @if (modo() === 'so-icone') { <span class="so-leitor">{{ rotulo() }}</span> } @else { <span>{{ rotulo() }}</span> }
  </span>`,
  host: { style: 'display: contents' }
})
export class Situacao {
  estado = input.required<string>();
  /** Texto próprio (ex.: "Atrasado 12 min"); sem ele, o nome da situação. */
  texto = input<string | null>(null);
  /** pilula (padrão), texto (sem fundo, para dentro do card) ou so-icone. */
  modo = input<'pilula' | 'texto' | 'so-icone'>('pilula');
  rotulo = computed(() => this.texto() ?? rotuloSituacao(this.estado()));
  icone = computed(() => ICONES[this.estado()] ?? 'M12 12h.01');
}
