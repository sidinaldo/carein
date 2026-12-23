import { Directive, ElementRef, OnDestroy, afterNextRender, inject, signal } from '@angular/core';

/** Diz se ainda há conteúdo escondido acima ou abaixo de uma lista que rola sozinha (o menu lateral
 *  em tela baixa), para a tela sinalizar só quando há mesmo o que rolar. O item da página atual
 *  (`aria-current="page"`) é trazido para a parte visível. */
@Directive({
  selector: '[indicaRolagem]', exportAs: 'indicaRolagem',
  host: { '(scroll)': 'medir()', '[class.tem-acima]': 'acima()', '[class.tem-abaixo]': 'abaixo()' }
})
export class IndicaRolagem implements OnDestroy {
  private el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  readonly acima = signal(false);
  readonly abaixo = signal(false);
  private tamanho?: ResizeObserver;
  private itens?: MutationObserver;
  private atual: Element | null = null;

  constructor() {
    afterNextRender(() => {
      this.tamanho = new ResizeObserver(() => { this.mostrarAtual(); this.medir(); });
      this.tamanho.observe(this.el);
      this.itens = new MutationObserver(() => {
        const a = this.el.querySelector('[aria-current=page]');
        if (a !== this.atual) { this.atual = a; this.mostrarAtual(); }
        this.medir();
      });
      this.itens.observe(this.el, { childList: true, subtree: true, attributes: true, attributeFilter: ['aria-current'] });
      this.atual = this.el.querySelector('[aria-current=page]');
      this.mostrarAtual();
      this.medir();
    });
  }
  ngOnDestroy() { this.tamanho?.disconnect(); this.itens?.disconnect(); }

  medir() {
    const { scrollTop, clientHeight, scrollHeight } = this.el;
    this.acima.set(scrollTop > 1);
    this.abaixo.set(scrollTop + clientHeight < scrollHeight - 1);
  }
  /** Rola uma "página" do menu, deixando um item em comum para não perder o lugar. */
  descer() { this.el.scrollBy({ top: Math.max(80, this.el.clientHeight - 48) }); }
  private mostrarAtual() { this.atual?.scrollIntoView({ block: 'nearest' }); }
}
