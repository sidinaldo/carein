import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RELER_TV_AO_VIVO_MS, RELER_TV_MS, TelaTvPagina } from './tv';
import { CanalTvServico, EventosCanalTv } from '../../nucleo/servicos/canal-tv.servico';
import { TelaTv } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** A TV: token só do fragmento, no corpo; revogado esvazia a tela. */
describe('Tela da TV', () => {
  let http: HttpTestingController;
  let hashAntes = '';
  /** O canal ao vivo de mentira: guarda o token e os eventos para o teste disparar. */
  let canal: { token: string | null; ev: EventosCanalTv | null; fechou: number; abertos: number };

  beforeEach(() => {
    hashAntes = location.hash;
    canal = { token: null, ev: null, fechou: 0, abertos: 0 };
    const falso: Partial<CanalTvServico> = {
      abrir: (token: string, ev: EventosCanalTv) => { canal.token = token; canal.ev = ev; canal.abertos++; return () => { canal.fechou++; }; }
    };
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(),
      { provide: CanalTvServico, useValue: falso }] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http?.verify(); http = undefined as never; history.replaceState(null, '', location.pathname + location.search + hashAntes); });

  const tela: TelaTv = {
    clinica: 'Clínica Demo', agora: '09:12',
    atual: { chave: '2', paciente: 'Maria S.', profissional: 'Dra. Ana Souza', hora: '09:10', sala: 'Sala 2' },
    anteriores: [{ chave: '1', paciente: 'José P.', profissional: 'Dr. Bruno Lima', hora: '09:00' }]
  };

  it('manda o token do fragmento no corpo e mostra a chamada atual', async () => {
    history.replaceState(null, '', location.pathname + location.search + '#t=abc123');
    const f = TestBed.createComponent(TelaTvPagina);
    f.detectChanges();
    const req = http.expectOne(`${API}/tv/chamadas`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ token: 'abc123' });
    expect(req.request.urlWithParams).not.toContain('abc123');
    req.flush(tela);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.paciente')?.textContent).toContain('Maria S.');
    expect(el.textContent).toContain('José P.');
    // Com sala: aparece junto do profissional; sem sala (o anterior), só o profissional.
    expect(el.querySelector('.atual .profissional')?.textContent).toContain('Sala 2');
    expect(el.querySelector('aside .prof')?.textContent?.trim()).toBe('Dr. Bruno Lima');
    f.componentInstance.ngOnDestroy();
  });

  it('token revogado esvazia a tela e para de ler', async () => {
    history.replaceState(null, '', location.pathname + location.search + '#t=velho');
    const f = TestBed.createComponent(TelaTvPagina);
    f.detectChanges();
    http.expectOne(`${API}/tv/chamadas`).flush({ erro: 'Este painel não está ligado.' }, { status: 404, statusText: 'Not Found' });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.textContent).toContain('Painel desligado');
    expect(el.querySelector('.paciente')).toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  it('sem token no endereço, nem pergunta ao servidor e explica que falta o link (não "desligado")', () => {
    history.replaceState(null, '', location.pathname + location.search);
    const f = TestBed.createComponent(TelaTvPagina);
    f.detectChanges();
    const texto = (f.nativeElement as HTMLElement).textContent ?? '';
    expect(texto).toContain('Falta o link do painel');
    expect(texto).toContain('Clínica › TV da sala');
    expect(texto).not.toContain('Painel desligado');
  });
  it('colar o link na mesma aba (só muda o fragmento) relê o token sem recarregar', async () => {
    history.replaceState(null, '', location.pathname + location.search);
    const f = TestBed.createComponent(TelaTvPagina);
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Falta o link do painel');
    history.replaceState(null, '', location.pathname + location.search + '#t=novo1');
    window.dispatchEvent(new HashChangeEvent('hashchange'));
    const req = http.expectOne(`${API}/tv/chamadas`);
    expect(req.request.body).toEqual({ token: 'novo1' });
    req.flush(tela);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.textContent).not.toContain('Falta o link do painel');
    expect(el.querySelector('.paciente')?.textContent).toContain('Maria S.');
    f.componentInstance.ngOnDestroy();
    // Depois de sair da tela, trocar o fragmento não lê mais nada.
    history.replaceState(null, '', location.pathname + location.search + '#t=outro');
    window.dispatchEvent(new HashChangeEvent('hashchange'));
    http.expectNone(`${API}/tv/chamadas`);
  });
  it('abre o canal ao vivo com o token e relê na hora quando a sala de espera muda', async () => {
    history.replaceState(null, '', location.pathname + location.search + '#t=vivo1');
    const f = TestBed.createComponent(TelaTvPagina);
    f.detectChanges();
    http.expectOne(`${API}/tv/chamadas`).flush({ ...tela, atual: null, anteriores: [] });
    expect(canal.token).toBe('vivo1');

    canal.ev!.conectado(true);
    canal.ev!.mudou();
    const req = http.expectOne(`${API}/tv/chamadas`);
    expect(req.request.body).toEqual({ token: 'vivo1' });
    req.flush(tela);
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelector('.paciente')?.textContent).toContain('Maria S.');

    f.componentInstance.ngOnDestroy();
    expect(canal.fechou).toBe(1);
  });

  it('painel desligado pelo canal: relê, esvazia e fecha o canal', async () => {
    history.replaceState(null, '', location.pathname + location.search + '#t=vivo2');
    const f = TestBed.createComponent(TelaTvPagina);
    f.detectChanges();
    http.expectOne(`${API}/tv/chamadas`).flush(tela);
    canal.ev!.desligado();
    http.expectOne(`${API}/tv/chamadas`).flush({ erro: 'Este painel não está ligado.' }, { status: 404, statusText: 'Not Found' });
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('Painel desligado');
    expect(canal.fechou).toBe(1);
    f.componentInstance.ngOnDestroy();
  });

  it('com o canal ligado relê só a cada 60 s; sem ele, a cada 10 s', () => {
    jasmine.clock().install();
    jasmine.clock().mockDate(new Date(2030, 0, 1, 9, 0, 0));
    try {
      history.replaceState(null, '', location.pathname + location.search + '#t=vivo3');
      const f = TestBed.createComponent(TelaTvPagina);
      f.detectChanges();
      http.expectOne(`${API}/tv/chamadas`).flush(tela);
      canal.ev!.conectado(true);
      jasmine.clock().tick(RELER_TV_MS);
      http.expectNone(`${API}/tv/chamadas`);
      jasmine.clock().tick(RELER_TV_AO_VIVO_MS - RELER_TV_MS);
      http.expectOne(`${API}/tv/chamadas`).flush(tela);
      // Caiu: volta a reler a cada 10 s.
      canal.ev!.conectado(false);
      jasmine.clock().tick(RELER_TV_MS);
      http.expectOne(`${API}/tv/chamadas`).flush(tela);
      f.componentInstance.ngOnDestroy();
    } finally {
      jasmine.clock().uninstall();
    }
  });
});
