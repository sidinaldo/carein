import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TrazerParaVista } from './trazer-para-vista';

@Component({
  imports: [TrazerParaVista],
  template: `
    <div class="caixa" style="height: 200px; overflow-y: auto">
      <div style="height: 600px">Lista</div>
      @if (confirmando()) { <div class="confirmar" style="height: 60px; margin: 0">Tem certeza?</div> }
      <div style="height: 600px">Lista</div>
      @if (aberto(); as id) { <section [trazerParaVista]="id" style="height: 80px">Detalhe {{ id }}</section> }
    </div>`
})
class Tela { confirmando = signal(false); aberto = signal(0); }

/** O bloco que nasce de um toque entra na parte visível, e de novo quando troca de item. */
describe('Trazer para a vista', () => {
  /** Só as rolagens DESTA tela: a de outro teste, ainda na fila, não entra na conta. */
  function montar() {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });
    const f = TestBed.createComponent(Tela);
    const el = f.nativeElement as HTMLElement;
    const rolou: Element[] = [];
    const original = Element.prototype.scrollIntoView;
    spyOn(Element.prototype, 'scrollIntoView').and.callFake(function (this: Element, o?: boolean | ScrollIntoViewOptions) {
      if (el.contains(this)) rolou.push(this);
      original.call(this, o);
    });
    // Timers de mesmo prazo saem na ordem em que entraram: o segundo só volta depois da rolagem pedida.
    const passo = async () => { await f.whenStable(); await new Promise(r => setTimeout(r)); await new Promise(r => setTimeout(r)); return rolou.length; };
    const inteiro = (seletor: string) => {
      const c = el.querySelector('.caixa')!.getBoundingClientRect(), b = el.querySelector(seletor)!.getBoundingClientRect();
      return b.top >= c.top - 1 && b.bottom <= c.bottom + 1;
    };
    return { f, el, passo, inteiro };
  }

  it('rola até a confirmação e até o detalhe, inclusive ao trocar de item, e o bloco fica inteiro à vista', async () => {
    const { f, el, passo, inteiro } = montar();
    expect(await passo()).toBe(0);
    f.componentInstance.confirmando.set(true);
    expect(await passo()).toBe(1);
    expect(inteiro('.confirmar')).toBeTrue();
    f.componentInstance.aberto.set(1);
    expect(await passo()).toBe(2);
    expect(inteiro('section')).toBeTrue();
    el.querySelector('.caixa')!.scrollTop = 0;
    f.componentInstance.aberto.set(2);
    expect(await passo()).toBe(3);
    expect(inteiro('section')).toBeTrue();
  });

  it('bloco que sumiu antes da vez não rola a tela', async () => {
    const { f, passo } = montar();
    await passo();
    f.componentInstance.confirmando.set(true); f.detectChanges();
    f.componentInstance.confirmando.set(false); f.detectChanges();
    expect(await passo()).toBe(0);
  });
});
