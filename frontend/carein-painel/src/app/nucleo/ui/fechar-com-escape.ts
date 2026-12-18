import { Directive, output } from '@angular/core';

/** Padrão de toda tela: painel lateral, modal e gaveta fecham com Escape. Coloque no elemento que
 *  só existe enquanto está aberto: `<aside class="painel-lateral" fecharComEscape (fechar)="...">`. */
@Directive({
  selector: '[fecharComEscape]',
  host: { '(document:keydown.escape)': 'aoEscape($event)' }
})
export class FecharComEscape {
  fechar = output<void>();
  aoEscape(e: Event) {
    if (e.defaultPrevented) return;
    e.preventDefault();
    this.fechar.emit();
  }
}
