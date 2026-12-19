import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SalaDeEsperaPagina } from './sala-de-espera';
import { ItemSalaDeEspera, SalaDeEspera } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** A sala de espera: três filas e só os botões que o servidor libera. */
describe('Sala de espera', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http?.verify(); http = undefined as never; });

  const base: ItemSalaDeEspera = {
    consultaId: 1, inicio: '09:00', fim: '09:30', profissionalId: 1, profissional: 'Dra. Ana', cor: '#2563eb', pacienteId: 1,
    paciente: 'Joana Prado', estado: 'agendada', chegouEm: null, chamadoEm: null, atrasoMinutos: 12, esperaMinutos: null,
    podeCheckIn: true, podeDesfazerCheckIn: false, podeChamar: false, podeFinalizar: false
  };
  const sala: SalaDeEspera = {
    data: '2026-12-18', agora: '09:12', atendidas: 3, faltas: 1,
    aChegar: [base],
    naSala: [{ ...base, consultaId: 2, paciente: 'Rita Nunes', estado: 'aguardando', chegouEm: '08:40', atrasoMinutos: null,
      esperaMinutos: 32, podeCheckIn: false, podeDesfazerCheckIn: true, podeChamar: true, podeFinalizar: true }],
    emAtendimento: [{ ...base, consultaId: 3, paciente: 'Caio Lima', estado: 'em_atendimento', chamadoEm: '09:05', atrasoMinutos: null,
      podeCheckIn: false, podeFinalizar: true }]
  };

  function abrir() {
    const f = TestBed.createComponent(SalaDeEsperaPagina);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    return f;
  }

  it('mostra as três filas, o atraso e a espera vindos do servidor', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.textContent).toContain('Atrasado 12 min');
    expect(el.textContent).toContain('Esperando há 32 min');
    expect(el.textContent).toContain('chamado às 09:05');
    expect(el.textContent).toContain('3 atendidas · 1 falta');
    expect(el.querySelector('.espera.longa')).not.toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  it('chamar pede ao servidor e relê a sala', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    const chamar = [...(f.nativeElement as HTMLElement).querySelectorAll('button')].find(b => b.textContent?.trim() === 'Chamar')!;
    chamar.click();
    const req = http.expectOne(`${API}/consultas/2/chamar`);
    expect(req.request.method).toBe('POST');
    req.flush({ id: 2, estado: 'em_atendimento' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });

  it('sem permissão no item, não há botão', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush({
      ...sala, aChegar: [{ ...base, podeCheckIn: false }], naSala: [], emAtendimento: []
    });
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelectorAll('.fila button').length).toBe(0);
    f.componentInstance.ngOnDestroy();
  });
  it('com o profissional ocupado, Chamar continua e "Encerrar e chamar" aparece ao lado, dizendo quem sai', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush({
      ...sala, naSala: [{ ...sala.naSala[0], encerraAntes: 'Caio L.' }]
    });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const botoes = [...el.querySelectorAll('button')].map(b => b.textContent?.trim());
    expect(botoes).toContain('Chamar');
    const botao = [...el.querySelectorAll('button')].find(b => b.textContent?.trim() === 'Encerrar e chamar')!;
    expect(el.querySelector('#' + botao.getAttribute('aria-describedby'))?.textContent).toContain('Encerra Caio L.');
    botao.click();
    const req = http.expectOne(`${API}/consultas/2/encerrar-e-chamar`);
    expect(req.request.method).toBe('POST');
    req.flush({ id: 2, estado: 'em_atendimento' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });

  it('atendimento esquecido de outro dia aparece com Encerrar, e some sem ele', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush({
      ...sala, esquecidos: [{ consultaId: 9, data: '2026-12-17', inicio: '16:00', profissional: 'Dra. Ana', paciente: 'Lia Souza',
        estado: 'em_atendimento', podeFinalizar: true }]
    });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const faixa = el.querySelector('.faixa-atencao')!;
    expect(faixa.textContent).toContain('1 atendimento de outro dia sem encerrar');
    expect(faixa.textContent).toContain('Lia Souza');
    expect(faixa.textContent).toContain('17/12/2026 às 16:00');
    (faixa.querySelector('button') as HTMLButtonElement).click();
    http.expectOne(`${API}/consultas/9/finalizar`).flush({ id: 9, estado: 'atendida' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.faixa-atencao')).toBeNull();
    f.componentInstance.ngOnDestroy();
  });
});
