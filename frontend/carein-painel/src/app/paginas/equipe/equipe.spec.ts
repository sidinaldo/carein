import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Equipe } from './equipe';
import { AuthServico, CHAVE_USUARIO } from '../../nucleo/servicos/auth.servico';
import { MembroEquipe } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** A equipe só desenha o que o servidor manda; o menu e as telas seguem a lista de gestos do
 *  servidor, e sem ela não há nada (sem fallback de admin). */
describe('Equipe e permissões', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); localStorage.clear(); });

  const PAPEIS = [{ papel: 'recepcionista', pode: ['ver_agenda', 'agendar'] }, { papel: 'medico', pode: ['ver_agenda', 'ler_prontuario'] }, { papel: 'dono', pode: ['ver_agenda', 'agendar', 'ler_prontuario', 'configurar_clinica'] }];

  function membro(p: Partial<MembroEquipe> = {}): MembroEquipe {
    return { id: 2, nome: 'Rita', email: 'rita@x.com', papel: 'recepcionista', ativo: true, ultimoAcessoEm: null,
      situacao: 'ativo', conviteExpiraEm: null, ...p };
  }

  it('sem a lista de gestos do servidor, nem o dono pode nada', () => {
    localStorage.setItem(CHAVE_USUARIO, JSON.stringify({ id: 1, nome: 'D', email: 'd@x', papel: 'dono', clinica: {} }));
    const auth = TestBed.inject(AuthServico);
    expect(auth.pode('gerenciar_equipe')).toBeFalse();
    expect(auth.atende()).toBeFalse();
  });

  it('pode segue a lista do servidor, não o papel', () => {
    localStorage.setItem(CHAVE_USUARIO, JSON.stringify({ id: 1, nome: 'R', email: 'r@x', papel: 'recepcionista', clinica: {},
      permissoes: ['ver_trilha'] }));
    const auth = TestBed.inject(AuthServico);
    expect(auth.pode('ver_trilha')).toBeTrue();
    expect(auth.atende()).toBeFalse();
  });

  it('convite: e-mail inválido mostra o erro no campo e não gera link', async () => {
    const f = TestBed.createComponent(Equipe);
    f.detectChanges();
    http.expectOne(`${API}/equipe/papeis`).flush(PAPEIS);
    http.expectOne(`${API}/equipe`).flush([membro()]);
    f.componentInstance.abrirConvite(); await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    const por = async (id: string, v: string) => { const c = el.querySelector<HTMLInputElement>('#' + id)!; c.value = v; c.dispatchEvent(new Event('input', { bubbles: true })); c.dispatchEvent(new FocusEvent('focusout', { bubbles: true })); await f.whenStable(); };
    const gerar = el.querySelector<HTMLButtonElement>('form button[type=submit]')!;
    await por('cnome', 'Maria'); await por('cemail', 'maria@');
    expect(el.querySelector('form [role=alert]')!.textContent).toContain('E-mail incompleto');
    expect(gerar.disabled).toBeTrue();
    await por('cemail', 'maria@clinica.com');
    expect(gerar.disabled).toBeFalse();
  });

  it('convite pendente oferece novo link e o link aparece uma vez para copiar', async () => {
    const f = TestBed.createComponent(Equipe);
    f.detectChanges();
    http.expectOne(`${API}/equipe/papeis`).flush(PAPEIS);
    http.expectOne(`${API}/equipe`).flush([membro({ situacao: 'convite_pendente' })]);
    await f.whenStable(); f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Convite enviado');

    const novo = Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes('Novo link'))!;
    novo.click();
    http.expectOne(`${API}/equipe/2/convite`).flush({ usuarioId: 2, token: 'TOKEN-ABC', expiraEm: '2026-12-24T10:00:00Z' });
    http.expectOne(`${API}/equipe`).flush([membro({ situacao: 'convite_pendente' })]);
    await f.whenStable(); f.detectChanges();
    const link = el.querySelector('.linha-link input') as HTMLInputElement;
    expect(link.value).toContain('/convite#TOKEN-ABC');
  });

  it('"Padrão" tira a exceção (manda nulo ao servidor)', async () => {
    const f = TestBed.createComponent(Equipe);
    f.detectChanges();
    http.expectOne(`${API}/equipe/papeis`).flush(PAPEIS);
    http.expectOne(`${API}/equipe`).flush([membro()]);
    f.componentInstance.abrirPermissoes(membro());
    http.expectOne(`${API}/equipe/2/permissoes`).flush({ usuarioId: 2, papel: 'recepcionista', editavel: true,
      gestos: [{ permissao: 'ver_trilha', doPapel: false, efetiva: true, excecao: true }] });
    f.componentInstance.alterarPermissao('ver_trilha', 'papel');
    const req = http.expectOne(`${API}/equipe/2/permissoes`);
    expect(req.request.body).toEqual({ permissao: 'ver_trilha', concedida: null });
    req.flush({ usuarioId: 2, papel: 'recepcionista', editavel: true, gestos: [] });
  });

  it('desativar pede confirmação na linha antes de chamar o servidor', async () => {
    const f = TestBed.createComponent(Equipe);
    f.detectChanges();
    http.expectOne(`${API}/equipe/papeis`).flush(PAPEIS);
    http.expectOne(`${API}/equipe`).flush([membro()]);
    await f.whenStable(); f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const botao = (t: string, dentro: ParentNode = el) => Array.from(dentro.querySelectorAll('button')).find(b => b.textContent?.trim() === t)!;
    botao('Desativar').click(); f.detectChanges();
    http.expectNone(r => r.url.includes('/equipe/2/'));
    const caixa = el.querySelector('.confirmar')!;
    expect(caixa.textContent).toContain('Desativar Rita?');
    botao('Desativar', caixa).click();
    http.expectOne(r => r.url.includes('/equipe/2/')).flush({});
    http.expectOne(`${API}/equipe`).flush([membro({ ativo: false, situacao: 'inativo' })]);
  });

  it('explica o que cada papel pode e não pode (do servidor) e mostra o último acesso', async () => {
    const f = TestBed.createComponent(Equipe);
    f.detectChanges();
    http.expectOne(`${API}/equipe/papeis`).flush(PAPEIS);
    const hoje = new Date(); hoje.setHours(9, 5, 0, 0);
    http.expectOne(`${API}/equipe`).flush([membro({ ultimoAcessoEm: hoje.toISOString() }), membro({ id: 3, nome: 'Bia' }),
      membro({ id: 4, nome: 'Caio', situacao: 'convite_pendente' })]);
    await f.whenStable(); f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const recepcao = el.querySelector('.papeis-grade section')!.textContent!;
    expect(recepcao).toContain('Marcar, remarcar e cancelar');
    expect(recepcao).toContain('Não pode: Ler o prontuário, Configurar a clínica');
    const acessos = [...el.querySelectorAll('td.ultimo-acesso')].map(t => t.textContent!.trim());
    expect(acessos).toEqual(['Hoje, 09:05', 'Nunca entrou', 'Ainda não aceitou o convite']);
    const c = f.componentInstance;
    const agora = new Date(2030, 2, 10, 12);
    expect(c.ultimoAcesso(membro({ ultimoAcessoEm: new Date(2030, 2, 9, 8, 0).toISOString() }), agora)).toBe('Ontem, 08:00');
    expect(c.ultimoAcesso(membro({ ultimoAcessoEm: new Date(2030, 2, 5, 8, 0).toISOString() }), agora)).toBe('Há 5 dias');
  });
});
