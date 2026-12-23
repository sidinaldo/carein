import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TrazerParaVista } from './trazer-para-vista';

@Component({
  imports: [TrazerParaVista],
  template: `
    @if (confirmando()) { <div class="confirmar">Tem certeza?</div> }
    @if (aberto(); as id) { <section [trazerParaVista]="id">Detalhe {{ id }}</section> }`
})
class Tela { confirmando = signal(false); aberto = signal(0); }

/** O bloco que nasce de um toque entra na parte visível, e de novo quando troca de item. */
describe('Trazer para a vista', () => {
  it('rola até a confirmação e até o detalhe, inclusive ao trocar de item', async () => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });
    const rolou = spyOn(Element.prototype, 'scrollIntoView');
    const f = TestBed.createComponent(Tela);
    const passo = async () => { await f.whenStable(); await new Promise(r => setTimeout(r, 5)); return rolou.calls.count(); };
    expect(await passo()).toBe(0);
    f.componentInstance.confirmando.set(true);
    expect(await passo()).toBe(1);
    f.componentInstance.aberto.set(1);
    expect(await passo()).toBe(2);
    f.componentInstance.aberto.set(2);
    expect(await passo()).toBe(3);
  });
});
