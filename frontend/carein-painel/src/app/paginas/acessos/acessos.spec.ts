import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { API } from '../../nucleo/api-base';
import { Acesso } from '../../nucleo/modelos';
import { Acessos } from './acessos';

describe('Histórico de acessos', () => {
  const linha = (p: Partial<Acesso>): Acesso => ({ id: 's1', usuarioId: 1, pessoa: 'Rita', quando: '2026-12-24T12:00:00Z', navegador: 'Chrome no Windows',
    ip: '200.1.2.3', situacao: 'aberta', texto: 'Aberta agora', fimEm: null, estaSessao: false, ...p });
  const pessoas = [{ id: 1, nome: 'Rita' }];

  it('mostra a frase do servidor, junta páginas sem repetir e filtra por pessoa', () => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(Acessos), el: HTMLElement = f.nativeElement;
    f.detectChanges();
    http.expectOne(`${API}/acessos?pagina=1`).flush({ acessos: [linha({}), linha({ id: 't9', situacao: 'senha_errada', texto: 'Não entrou: senha errada', navegador: null, ip: '::1' })], temMais: true, pessoas });
    f.detectChanges();
    expect(el.textContent).toContain('Aberta agora');
    expect(el.textContent).toContain('Não identificado');
    expect(el.textContent).toContain('::1 (acesso local)');

    f.componentInstance.mais();
    http.expectOne(`${API}/acessos?pagina=2`).flush({ acessos: [linha({ id: 't9' }), linha({ id: 's0' })], temMais: false, pessoas });
    f.detectChanges();
    expect(el.querySelectorAll('tbody tr').length).toBe(3);

    f.componentInstance.filtrar(1);
    http.expectOne(`${API}/acessos?pagina=1&usuarioId=1`).flush({ acessos: [], temMais: false, pessoas });
    f.detectChanges();
    expect(el.textContent).toContain('Nenhum acesso registrado');
    http.verify();
  });
});
