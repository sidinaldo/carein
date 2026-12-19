import { PrenderFoco } from './prender-foco';
import { Component, ElementRef, Injectable, effect, inject, signal, viewChild } from '@angular/core';

export interface PedidoDialogo { titulo: string; texto: string; confirmar: string; cancelar: string; perigo?: boolean; }

/** ===================== A PERGUNTA QUE NÃO SE DESFAZ =====================
 *  O padrão global de confirmação para o que PERDE trabalho (sair com alteração não salva, descartar).
 *  Uma pergunta por vez, em modal do próprio CareIn (nunca o `confirm` do navegador): foco no botão
 *  seguro, Escape = o botão seguro. Ação destrutiva comum continua com a confirmação em linha
 *  (`.confirmar`); este é para quando não há linha onde confirmar (troca de rota, fechar painel). */
@Injectable({ providedIn: 'root' })
export class DialogoServico {
  readonly atual = signal<PedidoDialogo | null>(null);
  private resolver: ((sim: boolean) => void) | null = null;
  /** Quem tinha o foco antes da pergunta: volta para ele se continuar na tela. */
  private origem: HTMLElement | null = null;

  confirmar(p: PedidoDialogo): Promise<boolean> {
    this.resolver?.(false);
    const ativo = typeof document !== 'undefined' ? document.activeElement : null;
    this.origem = ativo instanceof HTMLElement && ativo !== document.body ? ativo : null;
    this.atual.set(p);
    return new Promise(r => { this.resolver = r; });
  }

  responder(sim: boolean) {
    const r = this.resolver;
    this.resolver = null;
    this.atual.set(null);
    const origem = this.origem;
    this.origem = null;
    r?.(sim);
    // Depois de a tela reagir à resposta: se quem abriu a pergunta sumiu (o formulário fechou),
    // a própria tela decide para onde vai o foco.
    if (origem) setTimeout(() => { if (origem.isConnected && !document.activeElement?.closest('.dialogo')) origem.focus(); });
  }
}

@Component({
  imports: [PrenderFoco],
  selector: 'app-dialogo',
  template: `
    @if (servico.atual(); as p) {
      <div class="dialogo-fundo" (click)="servico.responder(false)"></div>
      <div class="dialogo" role="alertdialog" aria-modal="true" aria-labelledby="dialogo-titulo" aria-describedby="dialogo-texto" prenderFoco
           (keydown.escape)="$event.stopPropagation(); servico.responder(false)">
        <h2 id="dialogo-titulo">{{ p.titulo }}</h2>
        <p id="dialogo-texto">{{ p.texto }}</p>
        <div class="dialogo-acoes">
          <button #seguro type="button" class="btn" (click)="servico.responder(false)">{{ p.cancelar }}</button>
          <button type="button" class="btn btn-neutro" [class.btn-perigo-texto]="p.perigo" (click)="servico.responder(true)">{{ p.confirmar }}</button>
        </div>
      </div>
    }
  `
})
export class Dialogo {
  servico = inject(DialogoServico);
  private seguro = viewChild<ElementRef<HTMLButtonElement>>('seguro');
  constructor() {
    effect(() => { const b = this.seguro(); if (b) setTimeout(() => b.nativeElement.focus()); });
  }
}
