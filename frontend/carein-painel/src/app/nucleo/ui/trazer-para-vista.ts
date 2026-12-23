import { Directive, ElementRef, effect, inject, input } from '@angular/core';

/** O que aparece depois de um toque (a confirmação na linha, o detalhe abaixo da lista, o link gerado)
 *  entra na parte visível da tela: em janela baixa e no celular nascia fora dela e parecia que o botão
 *  não fazia nada. Toda `.confirmar` já vem assim; no resto, `[trazerParaVista]="id"` repete quando
 *  o id muda com o bloco já aberto. */
@Directive({ selector: '.confirmar, [trazerParaVista]', host: { class: 'traz-para-vista' } })
export class TrazerParaVista {
  trazerParaVista = input<unknown>();
  constructor() {
    const el = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    // Depois do foco que a tela dá ao botão seguro, para a posição final ser a do bloco inteiro.
    // Trocou de item ou o bloco sumiu antes da vez: a rolagem velha não acontece.
    effect(limpar => {
      this.trazerParaVista();
      const vez = setTimeout(() => el.scrollIntoView({ block: 'nearest' }));
      limpar(() => clearTimeout(vez));
    });
  }
}
