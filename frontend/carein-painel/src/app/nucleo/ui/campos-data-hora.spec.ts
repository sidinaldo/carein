import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { CampoData, CampoHora, deBr } from './campos-data-hora';

/** Data e hora em pt-BR em qualquer navegador; o valor trocado continua ISO. */
describe('campos de data e hora', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection()] }));
  it('dd/mm/aaaa vira aaaa-mm-dd só se a data existe', () => {
    expect(deBr('18/12/2026')).toBe('2026-12-18');
    expect(deBr('31/02/2026')).toBeNull();
    expect(deBr('2026-12-18')).toBeNull();
  });

  it('a data mostra dd/mm/aaaa e devolve ISO ao digitar', () => {
    const c = TestBed.createComponent(CampoData).componentInstance;
    let v: string | null = null;
    c.registerOnChange(x => v = x);
    c.writeValue('2026-12-18');
    expect(c.texto()).toBe('18/12/2026');
    const el = document.createElement('input'); el.value = '01012027';
    c.digitou({ target: el } as unknown as Event);
    expect(el.value).toBe('01/01/2027');
    expect(v as string | null).toBe('2027-01-01');
  });

  it('a hora é 24 h e completa o que a recepção digita curto', () => {
    const h = TestBed.createComponent(CampoHora).componentInstance;
    let v: string | null = null;
    h.registerOnChange(x => v = x);
    const el = document.createElement('input'); el.value = '1530';
    h.digitou({ target: el } as unknown as Event);
    expect(v as string | null).toBe('15:30');
    el.value = '9'; h.digitou({ target: el } as unknown as Event); h.tocado();
    expect(v as string | null).toBe('09:00');
    el.value = '2560'; h.digitou({ target: el } as unknown as Event);
    expect(h.invalido()).toBeTrue();
  });
});
