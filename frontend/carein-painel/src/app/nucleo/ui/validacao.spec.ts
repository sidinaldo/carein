import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TestBed } from '@angular/core/testing';
import { VALIDACAO, Validacao } from './validacao';
import { CampoHora } from './campos-data-hora';
import { AcoesFormulario } from './formulario';

@Component({
  imports: [FormsModule, CampoHora, AcoesFormulario, VALIDACAO],
  template: `<form>
    <input id="nome" name="nome" [valida]="v" campo="nome" aria-describedby="dica" [ngModel]="nome()" (ngModelChange)="nome.set($event)" />
    <app-erro-campo [de]="v" campo="nome" />
    <app-campo-hora idCampo="fim" name="fim" [valida]="v" campo="fim" [ngModel]="fim()" (ngModelChange)="fim.set($event)" />
    <app-erro-campo [de]="v" campo="fim" />
    <app-acoes-formulario [sujo]="true" [impedimento]="v.impedimento()" /></form>`
})
class Tela {
  nome = signal(''); fim = signal<string | null>('10:00');
  v = new Validacao<'nome' | 'fim'>(() => ({ nome: this.nome().trim() ? '' : 'Informe o nome.', fim: this.fim() ? '' : 'Informe a hora.' }));
}

describe('Validação dos formulários', () => {
  async function abrir() {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] });
    const f = TestBed.createComponent(Tela); await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    const c = (id: string) => el.querySelector<HTMLInputElement>('#' + id)!;
    const digitar = async (id: string, v: string) => { c(id).value = v; c(id).dispatchEvent(new Event('input', { bubbles: true })); await f.whenStable(); };
    const sair = async (id: string) => { c(id).dispatchEvent(new Event('blur')); c(id).dispatchEvent(new FocusEvent('focusout', { bubbles: true })); await f.whenStable(); };
    return { el, c, digitar, sair, salvar: () => el.querySelector<HTMLButtonElement>('button[type=submit]')! };
  }

  it('abre sem erro, mas com o Salvar desabilitado e o motivo escrito', async () => {
    const { el, salvar } = await abrir();
    expect(el.querySelector('[role=alert]')).toBeNull();
    expect(salvar().disabled).toBeTrue();
    const motivo = el.querySelector('#' + salvar().getAttribute('aria-describedby'))!;
    expect(motivo.textContent).toContain('Para salvar: Informe o nome.');
  });

  it('sair do campo mostra o erro ligado a ele; digitar apaga; válido habilita o Salvar', async () => {
    const { el, c, digitar, sair, salvar } = await abrir();
    await sair('nome');
    const erro = el.querySelector('[role=alert]')!;
    expect(erro.textContent).toBe('Informe o nome.');
    expect(c('nome').getAttribute('aria-invalid')).toBe('true');
    expect(c('nome').getAttribute('aria-describedby')).toBe(`${erro.id} dica`);
    await digitar('nome', 'Ana');
    expect(el.querySelector('[role=alert]')).toBeNull();
    expect(c('nome').getAttribute('aria-invalid')).toBeNull();
    expect(c('nome').getAttribute('aria-describedby')).toBe('dica');
    expect(salvar().disabled).toBeFalse();
  });

  it('hora apagada conta como vazia ao sair, e não como o valor de antes', async () => {
    const { el, c, digitar, sair, salvar } = await abrir();
    await digitar('nome', 'Ana'); await digitar('fim', ''); await sair('fim');
    expect(el.querySelector('[role=alert]')!.textContent).toBe('Informe a hora.');
    expect(c('fim').getAttribute('aria-invalid')).toBe('true');
    expect(salvar().disabled).toBeTrue();
  });
});
