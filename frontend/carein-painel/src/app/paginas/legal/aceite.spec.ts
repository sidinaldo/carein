import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AceiteLegalPagina } from './aceite';
import { API } from '../../nucleo/api-base';

/** O aceite: só libera o botão com todos marcados, e manda os ids ao servidor. */
describe('Aceite dos documentos legais', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: '**', children: [] }])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http?.verify(); http = undefined as never; });

  it('exige marcar cada documento e envia os ids', async () => {
    const f = TestBed.createComponent(AceiteLegalPagina);
    f.detectChanges();
    http.expectOne(`${API}/legal/pendencias`).flush({ pendentes: [
      { id: 7, tipo: 'termos_uso', versao: '1', titulo: 'Termos', conteudo: 'Parágrafo um.\n\nParágrafo dois.', publicadoEm: '2026-12-17' },
      { id: 8, tipo: 'politica_privacidade', versao: '1', titulo: 'Privacidade', conteudo: 'Texto.', publicadoEm: '2026-12-17' }
    ] });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const botao = [...el.querySelectorAll('button')].find(b => b.textContent?.includes('Aceitar'))!;
    expect(botao.disabled).toBeTrue();
    expect(el.querySelectorAll('.texto p').length).toBe(3);
    el.querySelectorAll<HTMLInputElement>('input[type=checkbox]').forEach(c => { c.checked = true; c.dispatchEvent(new Event('change')); });
    f.detectChanges();
    expect(botao.disabled).toBeFalse();
    botao.click();
    const req = http.expectOne(`${API}/legal/aceites`);
    expect(req.request.body).toEqual({ documentoIds: [7, 8] });
    req.flush(null);
  });
});
