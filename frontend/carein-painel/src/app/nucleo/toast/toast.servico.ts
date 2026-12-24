import { Injectable, signal } from '@angular/core';

export type TipoToast = 'info' | 'sucesso' | 'erro';

/** NEG-XX · um atalho no próprio aviso: "Abrir conversa". */
export interface AcaoDoToast {
  rotulo: string;
  link: string[];
  consulta?: Record<string, string | number>;
}

export interface Toast {
  id: number;
  tipo: TipoToast;
  texto: string;
  acao?: AcaoDoToast;
}

/** Notificação não-bloqueante. O Recupera não tem — lá o padrão é `erro = signal('')` por
 *  página mais a classe `.erro`, que funciona para o resultado de uma ação do usuário.
 *
 *  Com realtime isso não basta: a mensagem chega SEM ninguém ter clicado em nada, e não há
 *  "página" dona daquele aviso. Daí um serviço global, sem biblioteca. */
@Injectable({ providedIn: 'root' })
export class ToastServico {
  readonly toasts = signal<Toast[]>([]);
  private proximoId = 1;

  info(texto: string) { this.mostrar('info', texto); }
  /** Informação que precisa de tempo para ler: a pessoa foi levada a outra tela e quer saber o porquê. */
  aviso(texto: string) { this.mostrar('info', texto, 8000); }
  sucesso(texto: string) { this.mostrar('sucesso', texto); }
  erro(texto: string) { this.mostrar('erro', texto, 8000); }

  /** NEG-XX · o aviso que pede ação (o prazo do primeiro atendimento): com o atalho e mais tempo
   *  na tela — 15s, e não 4s, porque é para agir, e não só para saber. */
  comAcao(tipo: TipoToast, texto: string, acao: AcaoDoToast, duracao = 15_000) {
    this.mostrar(tipo, texto, duracao, acao);
  }

  /** Erros duram mais (8s): quem precisa ler uma falha precisa de mais tempo que quem lê
   *  "mensagem enviada". */
  private mostrar(tipo: TipoToast, texto: string, duracao = 4000, acao?: AcaoDoToast) {
    const id = this.proximoId++;
    this.toasts.update(atual => [...atual, { id, tipo, texto, acao }]);
    setTimeout(() => this.fechar(id), duracao);
  }

  fechar(id: number) {
    this.toasts.update(atual => atual.filter(t => t.id !== id));
  }
}
