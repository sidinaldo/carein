import { Component, provideZonelessChangeDetection } from '@angular/core';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { API } from '../api-base';
import { AuthServico, CHAVE_AVISO, CHAVE_TOKEN, CHAVE_USUARIO } from '../servicos/auth.servico';
import { guardaAlteracoes } from '../ui/formulario';
import { Login } from '../../paginas/login/login';
import { interceptorToken } from './interceptor-token';

@Component({ template: 'dados da clínica' })
class ComFormulario { temAlteracoes() { return true; } }

/** A sessão derrubada pelo servidor: este navegador esquece tudo e a tela de login diz por quê. */
describe('Sessão encerrada', () => {
  const FRASE = 'Sua sessão foi encerrada porque este login entrou em outro lugar.';
  let http: HttpTestingController, cliente: HttpClient, auth: AuthServico, router: Router;

  beforeEach(() => {
    localStorage.clear();
    localStorage.setItem(CHAVE_TOKEN, 'token-a');
    localStorage.setItem(CHAVE_USUARIO, JSON.stringify({ id: 1, nome: 'Rita', email: 'r@x', papel: 'recepcionista', clinica: {}, permissoes: [] }));
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(withInterceptors([interceptorToken])), provideHttpClientTesting(),
        provideRouter([{ path: 'entrar', component: Login }, { path: 'form', component: ComFormulario, canDeactivate: [guardaAlteracoes] }])]
    });
    http = TestBed.inject(HttpTestingController); cliente = TestBed.inject(HttpClient);
    auth = TestBed.inject(AuthServico); router = TestBed.inject(Router);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  const recusar = (corpo: object = { erro: FRASE, motivo: 'outro_login' }) => {
    cliente.get(`${API}/pacientes`).subscribe({ error: () => { } });
    http.expectOne(`${API}/pacientes`).flush(corpo, { status: 401, statusText: 'Unauthorized' });
  };

  it('401 apaga a sessão, vai ao login sem perguntar do formulário e mostra o motivo', async () => {
    await router.navigateByUrl('/form');
    recusar();
    expect(auth.autenticado()).toBeFalse();
    expect(localStorage.getItem(CHAVE_TOKEN)).toBeNull();
    await TestBed.inject(Router).navigateByUrl('/entrar');
    expect(router.url).toBe('/entrar');
    const f = TestBed.createComponent(Login);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelector('.aviso-sessao[role=alert]')?.textContent).toContain('entrou em outro lugar');
    expect(localStorage.getItem(CHAVE_AVISO)).toBe(FRASE); // sobrevive ao F5
  });

  it('o aviso some depois de entrar de novo', () => {
    recusar();
    auth.entrar('r@x', 'senha').subscribe();
    http.expectOne(`${API}/auth/login`).flush({ token: 'token-c', expiraEm: '', usuario: { id: 1 } });
    expect(auth.avisoDeSaida()).toBe('');
    expect(localStorage.getItem(CHAVE_AVISO)).toBeNull();
  });

  it('401 atrasado de um token antigo não derruba quem já entrou de novo', () => {
    cliente.get(`${API}/pacientes`).subscribe({ error: () => { } });
    localStorage.setItem(CHAVE_TOKEN, 'token-novo');
    http.expectOne(`${API}/pacientes`).flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(auth.autenticado()).toBeTrue();
  });

  it('Sair avisa o servidor com o token e não deixa aviso', async () => {
    await auth.sair();
    const r = http.expectOne(`${API}/auth/sair`);
    expect(r.request.headers.get('Authorization')).toBe('Bearer token-a');
    r.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(auth.autenticado()).toBeFalse();
    expect(auth.avisoDeSaida()).toBe('');
  });

  it('a resposta de "quem sou eu" que chega depois de sair não traz a pessoa de volta', async () => {
    auth.atualizar().subscribe();
    await auth.sair();
    http.expectOne(`${API}/auth/sair`).flush(null);
    http.expectOne(`${API}/auth/eu`).flush({ id: 1, nome: 'Rita' });
    expect(auth.autenticado()).toBeFalse();
  });

  it('outra aba do mesmo navegador caiu: esta cai junto, com o mesmo aviso', () => {
    localStorage.setItem(CHAVE_AVISO, FRASE);
    localStorage.removeItem(CHAVE_TOKEN);
    dispatchEvent(new StorageEvent('storage', { key: CHAVE_TOKEN, newValue: null }));
    expect(auth.autenticado()).toBeFalse();
    expect(auth.avisoDeSaida()).toBe(FRASE);
  });

  it('trocar a senha encerra a sessão deste navegador e pede a nova', () => {
    auth.trocarSenha('a', 'b').subscribe();
    http.expectOne(`${API}/auth/senha`).flush(null);
    expect(auth.autenticado()).toBeFalse();
    expect(auth.avisoDeSaida()).toContain('nova senha');
  });
});
