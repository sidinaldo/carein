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

  function abrir(especialidades: { id: number; nome: string }[] = [], turnos: object[] = [{ diaSemana: 1, inicio: '08:00', fim: '12:00' }]) {
    const f = TestBed.createComponent(GradePagina);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush([{ id: 3, nome: 'Dra. A', especialidades, sala: 'Sala 2' }]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(`${API}/bloqueios`).flush([]);
    http.expectOne(r => r.url === `${API}/feriados`).flush([]);
    http.expectOne(`${API}/profissionais/3/grade`).flush({ profissionalId: 3, turnos });
    http.expectOne(`${API}/profissionais/3/excecoes`).flush([]);
    f.detectChanges();
    return f.componentInstance;
  }

  it('monta a semana a partir do servidor e salva tudo de uma vez', () => {
    const c = abrir();
    expect(c.semana()[1]).toEqual([{ inicio: '08:00', fim: '12:00', especialidadeId: null, sala: '' }]);
    c.adicionarTurno(1); // começa onde o anterior terminou
    c.mudarTurno(1, 1, 'inicio', '14:00');
    c.mudarTurno(1, 1, 'fim', '18:00');
    c.salvarSemana();
    const req = http.expectOne(`${API}/profissionais/3/grade`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({ turnos: [
      { diaSemana: 1, inicio: '08:00', fim: '12:00', especialidadeId: null, sala: null },
      { diaSemana: 1, inicio: '14:00', fim: '18:00', especialidadeId: null, sala: null }] });
  });

  it('cada turno escolhe a especialidade ("Todas" por padrão) e pode trocar a sala', () => {
    const c = abrir([{ id: 7, nome: 'Cardiologia' }, { id: 8, nome: 'Clínica geral' }],
      [{ diaSemana: 1, inicio: '08:00', fim: '12:00', especialidadeId: 7, sala: null }, { diaSemana: 1, inicio: '14:00', fim: '18:00' }]);
    const selects = Array.from(document.querySelectorAll<HTMLSelectElement>('.turno-extra select'));
    expect(selects.length).toBe(2);
    expect(selects[1].options[0].textContent).toContain('Todas as especialidades');
    const sala = document.querySelector<HTMLInputElement>('.turno-extra .sala')!;
    expect(sala.placeholder).toContain('Sala 2');

    c.mudarTurno(1, 1, 'especialidadeId', 8);
    c.mudarTurno(1, 1, 'sala', ' Sala 5 ');
    c.salvarSemana();
    const req = http.expectOne(`${API}/profissionais/3/grade`);
    expect(req.request.body).toEqual({ turnos: [
      { diaSemana: 1, inicio: '08:00', fim: '12:00', especialidadeId: 7, sala: null },
      { diaSemana: 1, inicio: '14:00', fim: '18:00', especialidadeId: 8, sala: 'Sala 5' }] });
  });

  it('falha ao carregar os profissionais mostra erro com "Tentar de novo", não "Nenhum profissional"', () => {
    const f = TestBed.createComponent(GradePagina);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush({ erro: 'Muitas tentativas.' }, { status: 429, statusText: 'Too Many Requests' });
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(`${API}/bloqueios`).flush([]);
    http.expectOne(r => r.url === `${API}/feriados`).flush([]);
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.textContent).not.toContain('Nenhum profissional ativo');
    expect(el.querySelector('.erro-carga button')?.textContent).toContain('Tentar de novo');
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

  it('bloqueio sobre consultas marcadas mostra quem remarcar e não cancela nada', () => {
    const f = TestBed.createComponent(GradePagina);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(`${API}/bloqueios`).flush([]);
    http.expectOne(r => r.url === `${API}/feriados`).flush([]);
    const c = f.componentInstance;
    c.campoBloq('inicio', '2030-03-04T08:00');
    c.campoBloq('fim', '2030-03-04T12:00');
    c.criarBloqueio();
    http.expectOne(r => r.url === `${API}/bloqueios` && r.method === 'POST').flush({
      id: 9, profissionalId: null, profissionalNome: null, tipo: 'sala', inicio: '2030-03-04T08:00', fim: '2030-03-04T12:00',
      motivo: null, recorrencia: 'nenhuma', recorrenteAte: null,
      consultasAfetadas: [{ id: 5, profissionalNome: 'Dra. A', pacienteNome: 'Ana', inicio: '2030-03-04T09:00', motivo: 'Cai num bloqueio.' }]
    });
    http.expectOne(`${API}/bloqueios`).flush([]);
    f.detectChanges();
    const aviso: HTMLElement = f.nativeElement.querySelector('.aviso-afetadas');
    expect(aviso.textContent).toContain('1 consulta ficou fora do horário');
    expect(aviso.textContent).toContain('nenhuma consulta foi cancelada');
    expect(aviso.textContent).toContain('04/03/2030 09:00');
    expect(aviso.textContent).toContain('Ana');
  });

  it('mostra datas no formato brasileiro', () => {
    const c = abrir();
    expect(c.br('2030-03-04T10:00')).toBe('04/03/2030 10:00');
    expect(c.diaDaSemana('2030-03-04')).toBe('Segunda');
  });
});
