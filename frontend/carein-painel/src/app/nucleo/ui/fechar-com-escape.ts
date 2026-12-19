import { Directive, OnDestroy, output } from '@angular/core';

/** Padrão de toda tela: painel lateral, modal e gaveta fecham com Escape. Coloque no elemento que
 *  só existe enquanto está aberto: `<aside class="painel-lateral" fecharComEscape (fechar)="...">`.
 *  Com um sobre o outro (ficha aberta sobre o painel da consulta), Escape fecha só o de cima. */
@Directive({
  selector: '[fecharComEscape]',
  host: { '(document:keydown.escape)': 'aoEscape($event)' }
})
export class FecharComEscape implements OnDestroy {
  private static pilha: FecharComEscape[] = [];
  fechar = output<void>();
  constructor() { FecharComEscape.pilha.push(this); }
  ngOnDestroy() { FecharComEscape.pilha = FecharComEscape.pilha.filter(x => x !== this); }
  aoEscape(e: Event) {
    if (e.defaultPrevented || FecharComEscape.pilha[FecharComEscape.pilha.length - 1] !== this) return;
    e.preventDefault();
    this.fechar.emit();
  }
}
