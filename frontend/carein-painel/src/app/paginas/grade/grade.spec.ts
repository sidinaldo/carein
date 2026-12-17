import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { GradePagina } from './grade';
import { API } from '../../nucleo/api-base';

/** A grade manda a semana inteira, na hora local, e quem confere é o servidor. */
describe('Grade', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  function abrir() {
    const f = TestBed.createComponent(GradePagina);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush([{ id: 3, nome: 'Dra. A', especialidades: [] }]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(`${API}/bloqueios`).flush([]);
    http.expectOne(r => r.url === `${API}/feriados`).flush([]);
    http.expectOne(`${API}/profissionais/3/grade`).flush({ profissionalId: 3, turnos: [{ diaSemana: 1, inicio: '08:00', fim: '12:00' }] });
    http.expectOne(`${API}/profissionais/3/excecoes`).flush([]);
    return f.componentInstance;
  }

  it('monta a semana a partir do servidor e salva tudo de uma vez', () => {
    const c = abrir();
    expect(c.semana()[1]).toEqual([{ inicio: '08:00', fim: '12:00' }]);
    c.adicionarTurno(1); // começa onde o anterior terminou
    c.mudarTurno(1, 1, 'inicio', '14:00');
    c.mudarTurno(1, 1, 'fim', '18:00');
    c.salvarSemana();
    const req = http.expectOne(`${API}/profissionais/3/grade`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ turnos: [
      { diaSemana: 1, inicio: '08:00', fim: '12:00' }, { diaSemana: 1, inicio: '14:00', fim: '18:00' }] });
  });

  it('bloqueio sem repetição não manda data final', () => {
    const c = abrir();
    c.campoBloq('inicio', '2030-03-04T10:00');
    c.campoBloq('fim', '2030-03-04T12:00');
    c.campoBloq('recorrenteAte', '2030-04-01');
    c.criarBloqueio();
    const req = http.expectOne(`${API}/bloqueios`);
    expect(req.request.body.recorrenteAte).toBeNull();
    expect(req.request.body.profissionalId).toBeNull();
  });

  it('mostra datas no formato brasileiro', () => {
    const c = abrir();
    expect(c.br('2030-03-04T10:00')).toBe('04/03/2030 10:00');
    expect(c.diaDaSemana('2030-03-04')).toBe('Segunda');
  });
});
