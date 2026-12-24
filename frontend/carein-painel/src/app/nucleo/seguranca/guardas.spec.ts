import { Component, provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { CHAVE_USUARIO } from '../servicos/auth.servico';
import { ToastServico } from '../toast/toast.servico';
import { SEM_ACESSO, guardaAutenticado, guardaGesto } from './guardas';

@Component({ template: '' })
class Tela { }

describe('Tela sem acesso', () => {
  const montar = (permissoes: string[] | null) => {
    localStorage.clear();
    if (permissoes) localStorage.setItem(CHAVE_USUARIO, JSON.stringify({ id: 1, nome: 'Rita', papel: 'recepcionista', clinica: {}, permissoes }));
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([
        { path: 'entrar', component: Tela },
        { path: '', canActivate: [guardaAutenticado], children: [
          { path: 'inicio', component: Tela },
          { path: 'acessos', component: Tela, canActivate: [guardaGesto('ver_trilha')] }
        ] }
      ])]
    });
    return { router: TestBed.inject(Router), avisos: () => TestBed.inject(ToastServico).toasts().map(t => t.texto) };
  };
  afterEach(() => localStorage.clear());

  it('pelo endereço direto, volta para o Início com um aviso', async () => {
    const { router, avisos } = montar([]);
    await router.navigateByUrl('/acessos');
    expect(router.url).toBe('/inicio');
    expect(avisos()).toEqual([SEM_ACESSO]);
  });

  it('avisa também quem já estava no Início', async () => {
    const { router, avisos } = montar([]);
    await router.navigateByUrl('/inicio');
    await router.navigateByUrl('/acessos');
    expect(router.url).toBe('/inicio');
    expect(avisos()).toEqual([SEM_ACESSO]);
  });

  it('quem pode abre sem aviso, e sem sessão vai ao login sem aviso', async () => {
    const a = montar(['ver_trilha']);
    await a.router.navigateByUrl('/acessos');
    expect(a.router.url).toBe('/acessos');
    expect(a.avisos()).toEqual([]);
    TestBed.resetTestingModule();
    const b = montar(null);
    await b.router.navigateByUrl('/acessos');
    expect(b.router.url).toBe('/entrar');
    expect(b.avisos()).toEqual([]);
  });
});
