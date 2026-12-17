import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { provideZonelessChangeDetection } from '@angular/core';
import { OperadorPagina } from './operador';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { interceptorToken } from '../../nucleo/seguranca/interceptor-token';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { API } from '../../nucleo/api-base';

describe('OperadorPagina', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    sessionStorage.clear(); localStorage.clear();
    TestBed.configureTestingModule({
      imports: [OperadorPagina],
      providers: [provideZonelessChangeDetection(), provideRouter([{ path: '**', children: [] }]),
        provideHttpClient(withInterceptors([interceptorToken])), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('manda a chave só no cabeçalho, nunca o token da clínica, e não guarda a chave no navegador', async () => {
    spyOnProperty(TestBed.inject(AuthServico), 'token', 'get').and.returnValue('token-da-clinica');
    const f = TestBed.createComponent(OperadorPagina);
    f.componentInstance.chaveDigitada = 'chave-secreta-do-operador';
    f.componentInstance.entrar();
    const r = http.expectOne(`${API}/admin/operador/clinicas`);
    expect(r.request.headers.get('X-Chave-Admin')).toBe('chave-secreta-do-operador');
    expect(r.request.headers.has('Authorization')).toBeFalse();
    expect(r.request.urlWithParams).not.toContain('chave-secreta');
    r.flush([]);
    const planos = http.expectOne(`${API}/admin/operador/planos`);
    expect(planos.request.headers.get('X-Chave-Admin')).toBe('chave-secreta-do-operador');
    planos.flush([]);
    expect(JSON.stringify({ ...localStorage })).not.toContain('chave-secreta');
    expect(JSON.stringify({ ...sessionStorage })).not.toContain('chave-secreta');
    expect(f.componentInstance.chaveDigitada).toBe('');
  });

  it('chave errada esquece a chave e volta ao pedido, sem mandar para o login da clínica', async () => {
    const f = TestBed.createComponent(OperadorPagina);
    f.componentInstance.chaveDigitada = 'errada';
    f.componentInstance.entrar();
    http.expectOne(`${API}/admin/operador/clinicas`).flush({ erro: 'Chave inválida.' }, { status: 401, statusText: 'Unauthorized' });
    http.match(`${API}/admin/operador/planos`).forEach(r => r.flush({ erro: 'Chave inválida.' }, { status: 401, statusText: 'Unauthorized' }));
    expect(TestBed.inject(OperadorServico).temChave()).toBeFalse();
    expect(f.componentInstance.erroChave()).toBe('Chave inválida.');
  });
});
