import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Agenda, inicioDaSemana, somarDias } from './agenda';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { API } from '../../nucleo/api-base';
import { Consulta } from '../../nucleo/modelos';

/** A agenda desenha o que o servidor manda (consultas e horários livres), pede a marcação e, no 409,
 *  oferece o encaixe só a quem tem o gesto. O aviso ao vivo faz reler. */
describe('Agenda', () => {
  let http: HttpTestingController;
  const profs = [
    { id: 1, nome: 'Dra. Ana', cor: '#2563eb', duracaoPadraoMinutos: 30, ativo: true, registro: null, usuarioId: null, usuarioNome: null, especialidades: [] },
    { id: 2, nome: 'Dr. Bruno', cor: '#16a34a', duracaoPadraoMinutos: 30, ativo: true, registro: null, usuarioId: null, usuarioNome: null, especialidades: [] }
  ];
  const consulta = (o: Partial<Consulta>): Consulta => ({
    id: 10, profissionalId: 1, profissionalNome: 'Dra. Ana', profissionalCor: '#2563eb', pacienteId: 5, pacienteNome: 'Júlia',
    pacienteTelefone: null, tipoConsultaId: null, tipoConsultaNome: null, inicio: '2030-03-11T09:00', fim: '2030-03-11T09:30',
    estado: 'agendada', encaixe: false, observacao: null, origemId: null, remarcadaParaId: null, retornoDeId: null, retornoAte: null, ...o
  });

  function abrir(gestos: string[]) {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthServico).usuario.set({ id: 1, nome: 'Rita', email: 'r@x', papel: 'recepcionista', permissoes: gestos } as never);
    const f = TestBed.createComponent(Agenda);
    f.componentInstance.data.set('2030-03-11');
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush(profs);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    responder([consulta({}), consulta({ id: 11, estado: 'cancelada', pacienteNome: 'Cancelado' })]);
    f.detectChanges();
    return f;
  }
  function responder(consultas: Consulta[]) {
    http.expectOne(r => r.url === `${API}/consultas` && r.params.get('de') === '2030-03-11').flush(consultas);
    for (const p of profs) {
      http.expectOne(r => r.url === `${API}/profissionais/${p.id}/horarios`).flush({
        profissionalId: p.id, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0,
        dias: [{ data: '2030-03-11', horarios: [{ inicio: '08:00', fim: '08:30' }] }]
      });
    }
  }
  afterEach(() => { http?.verify(); http = undefined as never; });

  it('dia mostra os profissionais lado a lado, os livres e só as consultas que ocupam', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelectorAll('.cab').length).toBe(2);
    expect(el.querySelectorAll('.livre').length).toBe(2);
    const blocos = el.querySelectorAll('.consulta');
    expect(blocos.length).toBe(1);
    expect(blocos[0].textContent).toContain('Júlia');
    expect(el.textContent).not.toContain('Cancelado');
  });

  it('conflito no 409 oferece encaixe a quem pode, e o encaixe vai como pedido explícito', () => {
    const f = abrir(['ver_agenda', 'agendar', 'forcar_encaixe']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '09:00');
    c.escolherPaciente({ id: 5, nome: 'Júlia', telefone: null, dataNascimento: null, ativo: true });
    c.marcar();
    http.expectOne(r => r.url === `${API}/consultas` && r.method === 'POST').flush(
      { erro: 'O horário tem conflito.', conflitos: [{ motivo: 'ocupado', descricao: 'Já há consulta nesse horário.', com: null }] },
      { status: 409, statusText: 'Conflict' });
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('Já há consulta nesse horário.');
    expect(c.ofereceEncaixe()).toBeTrue();
    c.marcar(true);
    const req = http.expectOne(r => r.url === `${API}/consultas` && r.method === 'POST');
    expect(req.request.body.forcarEncaixe).toBeTrue();
    expect(req.request.body.inicio).toBe('2030-03-11T09:00');
  });

  it('sem o gesto de encaixe, o conflito não oferece forçar; quem só vê não marca', () => {
    const f = abrir(['ver_agenda']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '09:00');
    expect(c.painel()).toBeNull();
    expect(c.ofereceEncaixe()).toBeFalse();
  });

  it('o aviso ao vivo de um profissional visível faz reler a agenda', () => {
    const f = abrir(['ver_agenda']);
    TestBed.inject(AoVivoServico).agenda$.next(2);
    responder([consulta({ id: 12, pacienteNome: 'Nova' })]);
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('Nova');
  });

  it('se a agenda não carrega, avisa com "tentar de novo" e não mostra o dia como vazio', () => {
    const f = abrir(['ver_agenda']);
    const c = f.componentInstance;
    c.carregar();
    http.expectOne(r => r.url === `${API}/consultas`).flush({ erro: 'Fora do ar.' }, { status: 500, statusText: 'Erro' });
    http.match(r => r.url.includes('/horarios')); // cancelados junto com a falha
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.erro-carga')?.textContent).toContain('A agenda não carregou');
    expect(el.textContent).not.toContain('Sem horários neste dia');
    expect(el.querySelectorAll('.consulta').length).toBe(0);
  });

  it('a situação aparece com ícone e texto, nunca só pela cor', () => {
    const f = abrir(['ver_agenda']);
    const card: HTMLElement = f.nativeElement.querySelector('.consulta');
    expect(card.querySelector('.pilula-situacao svg')).toBeTruthy();
    expect(card.textContent).toContain('Agendada');
  });

  it('semana começa na segunda', () => {
    expect(inicioDaSemana('2030-03-17')).toBe('2030-03-11'); // domingo
    expect(inicioDaSemana('2030-03-13')).toBe('2030-03-11');
    expect(somarDias('2030-02-28', 1)).toBe('2030-03-01');
  });
});
