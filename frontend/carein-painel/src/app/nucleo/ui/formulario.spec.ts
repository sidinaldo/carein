import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { AuthServico } from '../servicos/auth.servico';
import { TestBed } from '@angular/core/testing';
import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { AcoesFormulario, guardaAlteracoes, mudou } from './formulario';
import { Dialogo, DialogoServico } from './dialogo';

@Component({
  imports: [AcoesFormulario, Dialogo],
  template: `<form><app-acoes-formulario [sujo]="sujo()" [salvoEm]="salvoEm()" textoFechar="Fechar" (descartar)="descartou = true" /></form><app-dialogo />`
})
class Hospede { sujo = signal(false); salvoEm = signal<string | null>(null); descartou = false; }

describe('Sistema de formulários', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideRouter([])] }));

  it('mudou compara o formulário com o original', () => {
    expect(mudou({ a: 1, b: [1, 2] }, { a: 1, b: [1, 2] })).toBeFalse();
    expect(mudou({ a: 1, b: [1] }, { a: 1, b: [1, 2] })).toBeTrue();
    expect(mudou(null, { a: 1 })).toBeFalse();
  });

  it('o rodapé diz o estado e só deixa salvar com mudança', () => {
    const f = TestBed.createComponent(Hospede);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const salvar = () => el.querySelector<HTMLButtonElement>('button[type=submit]')!;
    expect(salvar().disabled).toBeTrue();
    expect(el.textContent).toContain('Nada alterado');
    expect(el.textContent).toContain('Fechar');
    f.componentInstance.sujo.set(true); f.detectChanges();
    expect(salvar().disabled).toBeFalse();
    expect(el.textContent).toContain('Alterações não salvas');
    (el.querySelector('.btn-texto') as HTMLButtonElement).click();
    expect(f.componentInstance.descartou).toBeTrue();
    f.componentInstance.sujo.set(false); f.componentInstance.salvoEm.set('14:32'); f.detectChanges();
    expect(el.textContent).toContain('Salvo às 14:32');
  });

  it('a guarda só pergunta com alteração, e a resposta decide', async () => {
    const dialogo = TestBed.inject(DialogoServico);
    TestBed.inject(AuthServico).usuario.set({ id: 1 } as never);
    const rodar = (c: { temAlteracoes(): boolean }) =>
      TestBed.runInInjectionContext(() => guardaAlteracoes(c, null as never, null as never, null as never));
    expect(rodar({ temAlteracoes: () => false })).toBeTrue();
    const r = rodar({ temAlteracoes: () => true }) as Promise<boolean>;
    expect(dialogo.atual()?.confirmar).toBe('Sair sem salvar');
    dialogo.responder(true);
    expect(await r).toBeTrue();
  });

  it('o diálogo põe o foco no botão seguro e Escape responde não', async () => {
    const f = TestBed.createComponent(Hospede);
    f.detectChanges();
    const dialogo = TestBed.inject(DialogoServico);
    const r = dialogo.confirmar({ titulo: 'Sair sem salvar?', texto: 'x', confirmar: 'Sair', cancelar: 'Continuar editando' });
    f.detectChanges();
    await new Promise(res => setTimeout(res));
    const el = f.nativeElement as HTMLElement;
    expect(document.activeElement?.textContent?.trim()).toBe('Continuar editando');
    el.querySelector('.dialogo')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(await r).toBeFalse();
  });
});
