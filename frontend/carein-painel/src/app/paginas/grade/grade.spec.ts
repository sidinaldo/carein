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
    http.expectOne(`${API}/grade/hoje`).flush({ data: '2030-03-04', profissionais: [
      { id: 3, nome: 'Dra. A', cor: '#2563eb', situacao: 'atende', excecao: false, feriado: null, turnos: [{ inicio: '08:00', fim: '12:00' }], livre: [], sala: 'Sala 2' },
      { id: 4, nome: 'Dr. B', cor: '#16a34a', situacao: 'folga', excecao: false, feriado: null, turnos: [], livre: [], sala: null }] });
    http.expectOne(r => r.url === `${API}/profissionais`).flush([{ id: 3, nome: 'Dra. A', especialidades, sala: 'Sala 2' }]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(`${API}/bloqueios`).flush([]);
    http.expectOne(r => r.url === `${API}/feriados`).flush([]);
    http.expectOne(`${API}/profissionais/3/grade`).flush({ profissionalId: 3, turnos });
    http.expectOne(`${API}/profissionais/3/excecoes`).flush([]);
    f.detectChanges();
    return f.componentInstance;
  }

  it('turno sobreposto desabilita o Salvar grade, com o motivo no rodapé', () => {
    const c = abrir();
    c.adicionarTurno(1); c.mudarTurno(1, 1, 'inicio', '11:00'); c.mudarTurno(1, 1, 'fim', '15:00');
    TestBed.tick();
    expect(document.querySelector<HTMLButtonElement>('app-acoes-formulario button[type=submit]')!.disabled).toBeTrue();
    expect(document.querySelector('app-acoes-formulario .motivo-desabilitado')!.textContent).toContain('Para salvar grade: Corrija Segunda, turno 1.');
    c.salvarSemana();
    http.expectNone(`${API}/profissionais/3/grade`);
  });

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
    expect(sala.placeholder).toBe('');
    expect(document.querySelector('.sala-vazia')!.textContent).toBe('Usa a sala do profissional (Sala 2)');

    c.mudarTurno(1, 1, 'especialidadeId', 8);
    c.mudarTurno(1, 1, 'sala', ' Sala 5 ');
    c.salvarSemana();
    const req = http.expectOne(`${API}/profissionais/3/grade`);
    expect(req.request.body).toEqual({ turnos: [
      { diaSemana: 1, inicio: '08:00', fim: '12:00', especialidadeId: 7, sala: null },
      { diaSemana: 1, inicio: '14:00', fim: '18:00', especialidadeId: 8, sala: 'Sala 5' }] });
  });

  it('marca o que não foi salvo por dia e por turno, e Salvar só acende com mudança', () => {
    const c = abrir();
    expect(c.sujoSemana()).toBeFalse();
    c.mudarTurno(1, 0, 'fim', '11:00');
    c.adicionarTurno(3);
    expect(c.sujoSemana()).toBeTrue();
    expect(c.diaMudou()).toEqual([false, true, false, true, false, false, false]);
    expect(c.turnoMudou(1, 0)).toBeTrue();
    expect(c.turnoMudou(3, 0)).toBeTrue();
  });

  it('copia os turnos de um dia para os dias úteis', () => {
    const c = abrir();
    c.abrirCopia(1);
    expect(c.diasDestino()).toEqual([2, 3, 4, 5]);
    c.aplicarCopia();
    for (const d of [1, 2, 3, 4, 5]) expect(c.semana()[d]).toEqual([{ inicio: '08:00', fim: '12:00', especialidadeId: null, sala: '' }]);
    expect(c.semana()[0]).toEqual([]);
    expect(c.semana()[6]).toEqual([]);
    expect(c.sujoSemana()).toBeTrue();
  });

  it('copia a semana de outro profissional; especialidade que este não tem vira "Todas"', () => {
    const f = TestBed.createComponent(GradePagina);
    f.detectChanges();
    http.expectOne(`${API}/grade/hoje`).flush({ data: '2030-03-04', profissionais: [] });
    http.expectOne(r => r.url === `${API}/profissionais`).flush([
      { id: 3, nome: 'Dra. A', especialidades: [{ id: 7, nome: 'Cardiologia' }], sala: null },
      { id: 4, nome: 'Dr. B', especialidades: [], sala: null }]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(`${API}/bloqueios`).flush([]);
    http.expectOne(r => r.url === `${API}/feriados`).flush([]);
    http.expectOne(`${API}/profissionais/3/grade`).flush({ profissionalId: 3, turnos: [] });
    http.expectOne(`${API}/profissionais/3/excecoes`).flush([]);
    const c = f.componentInstance;
    c.copiarDeId.set(4);
    c.copiarSemanaDe();
    http.expectOne(`${API}/profissionais/4/grade`).flush({ profissionalId: 4, turnos: [
      { diaSemana: 2, inicio: '09:00', fim: '12:00', especialidadeId: 7, sala: 'Sala 3' },
      { diaSemana: 4, inicio: '13:00', fim: '17:00', especialidadeId: 99, sala: null }] });
    expect(c.semana()[2]).toEqual([{ inicio: '09:00', fim: '12:00', especialidadeId: 7, sala: 'Sala 3' }]);
    expect(c.semana()[4]).toEqual([{ inicio: '13:00', fim: '17:00', especialidadeId: null, sala: '' }]);
    expect(c.sujoSemana()).toBeTrue();
  });

  it('falha ao carregar os profissionais mostra erro com "Tentar de novo", não "Nenhum profissional"', () => {
    const f = TestBed.createComponent(GradePagina);
    f.detectChanges();
    http.expectOne(`${API}/grade/hoje`).flush({ data: '2030-03-04', profissionais: [] });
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
    http.expectOne(`${API}/grade/hoje`).flush({ data: '2030-03-04', profissionais: [] });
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

  it('mostra quem atende hoje, com turnos e sala, e quem não atende', () => {
    abrir();
    const linhas = [...document.querySelectorAll('.quem-hoje li')].map(l => l.textContent!.replace(/\s+/g, ' ').trim());
    expect(linhas[0]).toContain('Dra. A');
    expect(linhas[0]).toContain('08:00–12:00');
    expect(linhas[0]).toContain('Sala 2');
    expect(linhas[1]).toContain('Não atende hoje');
  });

  it('enquanto edita, confere a semana no servidor e avisa as consultas que ficariam fora, antes de salvar', () => {
    jasmine.clock().install();
    try {
      const c = abrir();
      c.mudarTurno(1, 0, 'fim', '10:00');
      TestBed.tick();
      jasmine.clock().tick(600);
      const req = http.expectOne(`${API}/profissionais/3/grade/simular`);
      expect(req.request.body.turnos[0].fim).toBe('10:00');
      req.flush({ profissionalId: 3, turnos: [], consultasAfetadas: [{ id: 9, profissionalNome: 'Dra. A', pacienteNome: 'Júlia', inicio: '2030-03-04T11:00', motivo: 'fora da grade' }] });
      TestBed.tick();
      const previa = document.querySelector('.previa-grade')!.textContent!;
      expect(previa).toContain('1 consulta fica fora do horário');
      expect(previa).toContain('Júlia');

      c.mudarTurno(1, 0, 'fim', '07:00');
      TestBed.tick();
      expect(c.turnoInvalido(1, 0)).toBeTrue();
      jasmine.clock().tick(600);
      http.expectOne(`${API}/profissionais/3/grade/simular`).flush({ erro: 'Turno de segunda: o fim precisa ser depois do início.' }, { status: 400, statusText: 'Bad' });
      TestBed.tick();
      expect(document.querySelector('.previa-grade')!.textContent).toContain('Não dá para salvar assim');
    } finally { jasmine.clock().uninstall(); }
  });
});
