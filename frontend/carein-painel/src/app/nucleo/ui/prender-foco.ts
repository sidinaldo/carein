import { AfterViewInit, Directive, ElementRef, OnDestroy, inject, input } from '@angular/core';

const FOCAVEIS = 'a[href], button:not([disabled]), input:not([disabled]):not([type=hidden]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

/**
 * Padrão de modal: o Tab não sai da janela enquanto ela está aberta (volta do último ao primeiro e
 * vice-versa). Ao abrir, o foco entra na janela (se a tela não o pôs num campo); ao fechar, volta a quem
 * abriu, se ainda estiver perdido. `[prenderFoco]="false"` desliga (painel lateral que convive com a tela atrás).
 */
@Directive({
  selector: '[prenderFoco]',
  host: { '(keydown.tab)': 'aoTab($event)', '(keydown.shift.tab)': 'aoTab($event)' }
})
export class PrenderFoco implements AfterViewInit, OnDestroy {
  prenderFoco = input<boolean | ''>(true);
  private el = inject<ElementRef<HTMLElement>>(ElementRef);
  private quemAbriu = document.activeElement as HTMLElement | null;

  ngAfterViewInit() {
    if (this.prenderFoco() === false) return;
    setTimeout(() => {
      const el = this.el.nativeElement;
      if (el.isConnected && !el.contains(document.activeElement)) el.querySelector<HTMLElement>(FOCAVEIS)?.focus();
    });
  }
  ngOnDestroy() {
    setTimeout(() => {
      const perdido = !document.activeElement || document.activeElement === document.body;
      if (perdido && this.quemAbriu?.isConnected) this.quemAbriu.focus();
    });
  }

  aoTab(ev: Event) {
    if (this.prenderFoco() === false) return;
    const e = ev as KeyboardEvent;
    const itens = [...this.el.nativeElement.querySelectorAll<HTMLElement>(FOCAVEIS)].filter(x => x.offsetParent !== null || x === document.activeElement);
    if (!itens.length) return;
    const primeiro = itens[0], ultimo = itens[itens.length - 1], atual = document.activeElement;
    if (e.shiftKey && (atual === primeiro || !this.el.nativeElement.contains(atual))) { e.preventDefault(); ultimo.focus(); }
    else if (!e.shiftKey && (atual === ultimo || !this.el.nativeElement.contains(atual))) { e.preventDefault(); primeiro.focus(); }
  }
}
