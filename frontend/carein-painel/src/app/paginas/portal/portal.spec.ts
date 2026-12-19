import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { Portal, formatarTelefonePortal, rotuloSemanaPortal, somarDiasPortal, tokenDoFragmento } from './portal';
import { API } from '../../nucleo/api-base';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { interceptorToken } from '../../nucleo/seguranca/interceptor-token';
import { PortalDaClinica } from '../../nucleo/modelos';

/** O portal mostra só o que a API ofereceu, manda o horário escolhido e nunca leva o token de quem
 *  estiver logado no mesmo navegador. */
describe('Portal', () => {
  let http: HttpTestingController;
  const clinica = (o: Partial<PortalDaClinica> = {}): PortalDaClinica => ({
    nome: 'Clínica Sol', telefone: '(84) 3333-0000', endereco: 'Rua A, 10', hoje: '2030-03-11', ate: '2030-04-10', exigeAprovacao: false,
    especialidades: [{ id: 7, nome: 'Cardiologia' }],
    profissionais: [{ id: 1, nome: 'Dra. Ana', especialidadeIds: [7] }, { id: 2, nome: 'Dr. Bruno', especialidadeIds: [7] }], ...o
  });

  function abrir(c: PortalDaClinica | null, fragmento: string | null = null) {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(withInterceptors([interceptorToken])), provideHttpClientTesting(),
        provideRouter([]), { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ slug: 'sol' }), fragment: fragmento } } }]
    });
    http = TestBed.inject(HttpTestingController);
    spyOnProperty(TestBed.inject(AuthServico), 'token', 'get').and.returnValue('token-da-recepcao');
    const f = TestBed.createComponent(Portal);
    f.detectChanges();
    const req = http.expectOne(`${API}/portal/sol`);
    expect(req.request.headers.has('Authorization')).toBeFalse();
    if (c) req.flush(c); else req.flush({ erro: 'Agenda online não encontrada.' }, { status: 404, statusText: 'Not Found' });
    f.detectChanges();
    return f;
  }
  afterEach(() => { http?.verify(); http = undefined as never; });

  it('slug desligado ou inexistente mostra indisponível', () => {
    const f = abrir(null);
    expect(f.nativeElement.textContent).toContain('Agenda online indisponível');
  });

  it('especialidade de um profissional só: o total é o do caminho real (1 de 3, 2 de 3)', () => {
    const f = abrir(clinica({
      especialidades: [{ id: 7, nome: 'Cardiologia' }, { id: 8, nome: 'Pediatria' }],
      profissionais: [{ id: 1, nome: 'Dra. Ana', especialidadeIds: [7] }, { id: 2, nome: 'Dr. Bruno', especialidadeIds: [8] }]
    }));
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('.passo-de')?.textContent).toContain('Passo 1 de 3');
    (Array.from(el.querySelectorAll('.opcao')).find(b => b.textContent!.includes('Cardiologia')) as HTMLButtonElement).click();
    http.expectOne(r => r.url === `${API}/portal/sol/horarios`).flush({ dias: [] });
    f.detectChanges();
    expect(el.querySelector('.passo-de')?.textContent).toContain('Passo 2 de 3');
  });

  it('especialidade, primeiro disponível sem repetir a hora, dados e marcação', () => {
    const f = abrir(clinica());
    const el = f.nativeElement as HTMLElement;
    (Array.from(el.querySelectorAll('.opcao')).find(b => b.textContent!.includes('Cardiologia')) as HTMLButtonElement).click();
    f.detectChanges();
    (el.querySelector('.opcao.destaque') as HTMLButtonElement).click();
    const h = http.expectOne(r => r.url === `${API}/portal/sol/horarios`);
    expect(h.request.params.get('especialidadeId')).toBe('7');
    expect(h.request.params.get('profissionalId')).toBeNull();
    expect(h.request.params.get('ate')).toBe('2030-03-17');
    h.flush({ dias: [{ data: '2030-03-12', horarios: [{ profissionalId: 1, inicio: '08:00' }, { profissionalId: 2, inicio: '08:00' }, { profissionalId: 2, inicio: '08:30' }] }] });
    f.detectChanges();
    const horas = Array.from(el.querySelectorAll('.hora')).map(b => b.textContent!.trim());
    expect(horas).toEqual(['08:00', '08:30']);
    // O total de passos fica igual do começo ao fim.
    expect(el.querySelector('.passo-de')?.textContent).toContain('Passo 3 de 4');

    (el.querySelectorAll('.hora')[1] as HTMLButtonElement).click();
    f.detectChanges();
    // O resumo de "Seus dados" já diz onde é e o telefone da clínica.
    const onde = el.querySelector('.resumo .onde')!.textContent!;
    expect(onde).toContain('Rua A, 10');
    expect(onde).toContain('(84) 3333-0000');
    expect(el.querySelector('.resumo .onde a')!.getAttribute('href')).toContain('maps');
    f.componentInstance.nome.set('Joana Silva');
    f.componentInstance.whatsapp.set('(84) 99777-1111');
    f.componentInstance.marcar();
    const m = http.expectOne(`${API}/portal/sol/marcar`);
    // A especialidade escolhida vai junto: o servidor confere que o horário é de um turno dela.
    expect(m.request.body).toEqual({ profissionalId: 2, inicio: '2030-03-12T08:30', nome: 'Joana Silva', whatsapp: '(84) 99777-1111', especialidadeId: 7 });
    expect(m.request.headers.has('Authorization')).toBeFalse();
    m.flush({ clinica: 'Clínica Sol', profissional: 'Dr. Bruno', data: '2030-03-12', hora: '08:30', aguardaAprovacao: false, telefoneClinica: '(84) 3333-0000', endereco: 'Rua A, 10' });
    f.detectChanges();
    expect(el.textContent).toContain('Consulta marcada');
    expect(el.textContent).toContain('08:30');
    const ondeFeito = el.querySelector('.feito .resumo .onde')!;
    expect(ondeFeito.textContent).toContain('Rua A, 10');
    expect(ondeFeito.querySelector('a.telefone')!.getAttribute('href')).toBe('tel:+558433330000');
  });

  it('horário tomado no meio do caminho volta para a lista atualizada', () => {
    const f = abrir(clinica({ especialidades: [], profissionais: [{ id: 1, nome: 'Dra. Ana', especialidadeIds: [] }] }));
    // Um profissional só e sem especialidade: vai direto aos horários dele.
    const h = http.expectOne(r => r.url === `${API}/portal/sol/horarios`);
    expect(h.request.params.get('profissionalId')).toBe('1');
    h.flush({ dias: [{ data: '2030-03-12', horarios: [{ profissionalId: 1, inicio: '09:00' }] }] });
    f.detectChanges();
    f.componentInstance.escolherHorario('2030-03-12', { profissionalId: 1, inicio: '09:00' });
    f.componentInstance.nome.set('Joana Silva'); f.componentInstance.whatsapp.set('84997771111');
    f.componentInstance.marcar();
    http.expectOne(`${API}/portal/sol/marcar`).flush({ erro: 'Esse horário não está mais disponível. Escolha outro.' }, { status: 409, statusText: 'Conflict' });
    expect(f.componentInstance.passo()).toBe('horario');
    http.expectOne(r => r.url === `${API}/portal/sol/horarios`).flush({ dias: [] });
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('não está mais disponível');
  });

  it('soma dias no calendário', () => {
    expect(somarDiasPortal('2030-02-26', 6)).toBe('2030-03-04');
  });

  it('lê o token de remarcação só do fragmento', () => {
    expect(tokenDoFragmento('r=0123456789abcdef0123')).toBe('0123456789abcdef0123');
    expect(tokenDoFragmento('x=1&r=0123456789abcdef0123')).toBe('0123456789abcdef0123');
    expect(tokenDoFragmento('r=curto')).toBeNull();
    expect(tokenDoFragmento(null)).toBeNull();
  });

  it('com o link do WhatsApp, remarca a consulta do mesmo profissional sem pedir dados', () => {
    const token = 'abcdef0123456789abcdef01';
    const f = abrir(clinica(), `r=${token}`);
    const el = f.nativeElement as HTMLElement;
    const ler = http.expectOne(`${API}/portal/sol/remarcacao`);
    expect(ler.request.body).toEqual({ token });
    expect(ler.request.headers.has('Authorization')).toBeFalse();
    ler.flush({ profissionalId: 2, profissional: 'Dr. Bruno', data: '2030-03-12', hora: '09:00' });
    const h = http.expectOne(r => r.url === `${API}/portal/sol/horarios`);
    expect(h.request.params.get('profissionalId')).toBe('2');
    h.flush({ dias: [{ data: '2030-03-13', horarios: [{ profissionalId: 2, inicio: '10:30' }] }] });
    f.detectChanges();
    expect(el.textContent).toContain('Remarcar sua consulta');

    (el.querySelector('.hora') as HTMLButtonElement).click();
    f.detectChanges();
    expect(el.querySelector('#pnome')).toBeNull();
    (Array.from(el.querySelectorAll('button')).find(b => b.textContent!.includes('Confirmar novo horário')) as HTMLButtonElement).click();
    const r = http.expectOne(`${API}/portal/sol/remarcacao/confirmar`);
    expect(r.request.body).toEqual({ token, inicio: '2030-03-13T10:30' });
    r.flush({ clinica: 'Clínica Sol', profissional: 'Dr. Bruno', data: '2030-03-13', hora: '10:30', aguardaAprovacao: false,
      telefoneClinica: null, endereco: null });
    f.detectChanges();
    expect(el.textContent).toContain('Consulta remarcada');
  });

  it('link que não vale mais avisa e deixa marcar normalmente', () => {
    const f = abrir(clinica(), 'r=abcdef0123456789abcdef01');
    http.expectOne(`${API}/portal/sol/remarcacao`).flush({ erro: 'x' }, { status: 404, statusText: 'Not Found' });
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('não vale mais');
    expect(f.nativeElement.textContent).toContain('Qual especialidade?');
  });
});

describe('Portal: textos em pt-BR', () => {
  it('formata o WhatsApp enquanto digita', () => {
    expect(formatarTelefonePortal('84')).toBe('(84');
    expect(formatarTelefonePortal('8499911')).toBe('(84) 9991-1');
    expect(formatarTelefonePortal('84999112233')).toBe('(84) 99911-2233');
    expect(formatarTelefonePortal('8432224455')).toBe('(84) 3222-4455');
  });
  it('dá nome à semana', () => {
    expect(rotuloSemanaPortal('2026-12-18')).toBe('18 a 24 de dezembro');
    expect(rotuloSemanaPortal('2026-12-28')).toBe('28 de dezembro a 3 de janeiro');
  });
});
