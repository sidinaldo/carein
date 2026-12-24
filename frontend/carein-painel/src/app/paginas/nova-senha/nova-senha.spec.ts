import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { API } from '../../nucleo/api-base';
import { interceptorToken } from '../../nucleo/seguranca/interceptor-token';
import { CHAVE_TOKEN } from '../../nucleo/servicos/auth.servico';
import { NovaSenha } from './nova-senha';

describe('Link de nova senha', () => {
  let http: HttpTestingController;
  const caminho = location.pathname + location.search;
  beforeEach(() => {
    localStorage.setItem(CHAVE_TOKEN, 'de-outra-pessoa');
    history.replaceState(null, '', caminho + '#tok-1');
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(withInterceptors([interceptorToken])), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); history.replaceState(null, '', caminho); });

  it('tira o token do endereço, não usa a sessão deste navegador e cria a senha', () => {
    const f = TestBed.createComponent(NovaSenha), c = f.componentInstance, el: HTMLElement = f.nativeElement;
    f.detectChanges();
    expect(location.hash).toBe('');
    const q = http.expectOne(`${API}/nova-senha/consultar`);
    expect(q.request.body).toEqual({ token: 'tok-1' });
    expect(q.request.headers.has('Authorization')).toBeFalse();
    q.flush({ nome: 'Rita', email: 'r@x', clinica: 'Exemplo' });
    f.detectChanges();
    const botao = () => el.querySelector<HTMLButtonElement>('button[type=submit]')!;
    expect(botao().disabled).toBeTrue();
    c.senha.set('senha-nova-123'); c.repetir.set('senha-nova-123');
    f.detectChanges();
    expect(botao().disabled).toBeFalse();
    c.criar();
    http.expectOne(`${API}/nova-senha/criar`).flush(null);
    f.detectChanges();
    expect(el.textContent).toContain('Senha criada');
  });

  it('link usado ou vencido mostra a frase do servidor, sem formulário', () => {
    const f = TestBed.createComponent(NovaSenha);
    f.detectChanges();
    http.expectOne(`${API}/nova-senha/consultar`).flush({ erro: 'Este link não vale mais.' }, { status: 404, statusText: 'Not Found' });
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('Este link não vale mais.');
    expect(f.nativeElement.querySelector('form')).toBeNull();
  });
});
