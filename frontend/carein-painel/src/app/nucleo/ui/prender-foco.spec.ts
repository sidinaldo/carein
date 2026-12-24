import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { PrenderFoco } from './prender-foco';

@Component({
  imports: [PrenderFoco],
  template: `<button id="abre" (click)="aberto.set(true)">Abrir</button>
    @if (aberto()) { <div prenderFoco><button id="fecha" (click)="aberto.set(false)">Fechar</button><input id="campo" /></div> }`
})
class Tela { aberto = signal(false); }

describe('PrenderFoco', () => {
  const espera = () => new Promise(r => setTimeout(r));

  it('leva o foco para a janela ao abrir e devolve a quem abriu ao fechar', async () => {
    await TestBed.configureTestingModule({ imports: [Tela], providers: [provideZonelessChangeDetection()] }).compileComponents();
    const f = TestBed.createComponent(Tela);
    document.body.appendChild(f.nativeElement);
    await f.whenStable();
    const abre = f.nativeElement.querySelector('#abre') as HTMLButtonElement;
    abre.focus(); abre.click();
    await f.whenStable(); await espera();
    expect(document.activeElement!.id).toBe('fecha');
    (document.activeElement as HTMLElement).click();
    await f.whenStable(); await espera();
    expect(document.activeElement).toBe(abre);
    f.nativeElement.remove();
  });
});
