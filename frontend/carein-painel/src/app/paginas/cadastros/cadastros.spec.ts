import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Cadastros } from './cadastros';
import { API } from '../../nucleo/api-base';

/** Os cadastros só mandam o que a pessoa escolheu; cor vazia vai nula (o servidor escolhe da paleta). */
describe('Cadastros', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  function abrir() {
    const f = TestBed.createComponent(Cadastros);
    f.detectChanges();
    http.expectOne(`${API}/equipe`).flush([]);
    http.expectOne(`${API}/profissionais/opcoes`).flush({ cores: ['#2563eb', '#059669'], duracoes: [15, 20, 30, 40, 60], salas: ['Sala 1', 'Sala 2'] });
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(r => r.url === `${API}/especialidades`).flush([{ id: 7, nome: 'Cardiologia', ativa: true }, { id: 8, nome: 'Velha', ativa: false }]);
    return f;
  }

  it('novo profissional sem cor manda cor nula e só especialidades marcadas', () => {
    const c = abrir().componentInstance;
    c.novoProfissional();
    expect(c.especialidadesDoForm().map(e => e.id)).toEqual([7]);
    c.campoProf('nome', 'Dra. Ana');
    c.alternarEspecialidade(7, true);
    c.salvarProfissional();
    const req = http.expectOne(`${API}/profissionais`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(jasmine.objectContaining({ nome: 'Dra. Ana', cor: null, especialidadeIds: [7], usuarioId: null }));
    req.flush({});
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(r => r.url === `${API}/especialidades`).flush([]);
    http.expectOne(`${API}/profissionais/opcoes`).flush({ cores: [], duracoes: [], salas: [] });
  });

  it('editar mantém a especialidade desativada que o profissional já tinha', () => {
    const c = abrir().componentInstance;
    c.editarProfissional({ id: 1, nome: 'Dr. B', registro: null, duracaoPadraoMinutos: 30, cor: '#2563eb', ativo: true,
      usuarioId: null, usuarioNome: null, especialidades: [{ id: 8, nome: 'Velha' }] });
    expect(c.especialidadesDoForm().map(e => e.id)).toEqual([7, 8]);
  });

  it('tipo sem preço manda preço nulo', () => {
    const c = abrir().componentInstance;
    c.novoTipo();
    c.campoTipo('nome', 'Retorno');
    c.campoTipo('duracao', 20);
    c.salvarTipo();
    const req = http.expectOne(`${API}/tipos-consulta`);
    expect(req.request.body).toEqual({ nome: 'Retorno', duracaoMinutos: 20, precoReferencia: null });
    req.flush({});
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(r => r.url === `${API}/especialidades`).flush([]);
  });

  it('painel do profissional: duração e cor em opções, sala das já usadas e especialidade por busca', async () => {
    const f = abrir();
    const c = f.componentInstance;
    c.novoProfissional();
    f.detectChanges(); await f.whenStable(); f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('aside.painel-lateral[role=dialog]')).not.toBeNull();
    expect([...el.querySelectorAll('.segmentado [role=radio]')].map(b => b.textContent?.trim())).toEqual(['15 min', '20 min', '30 min', '40 min', '60 min']);
    expect(el.querySelectorAll('.paleta .cor').length).toBe(2);
    c.campoProf('nome', 'Dra. Ana Souza'); f.detectChanges();
    expect(el.querySelector('.paleta .cor')?.textContent?.trim()).toBe('AS');
    (el.querySelectorAll('.salas .chip')[1] as HTMLButtonElement).click();
    c.buscaEsp.set('cardio'); f.detectChanges();
    expect(c.sugeridas().map(e => e.nome)).toEqual(['Cardiologia']);
    (el.querySelector('.sugestoes .chip') as HTMLButtonElement).click(); f.detectChanges();
    expect(el.querySelector('.chip.escolhido')?.textContent).toContain('Cardiologia');
    c.salvarProfissional();
    const req = http.expectOne(`${API}/profissionais`);
    expect(req.request.body).toEqual(jasmine.objectContaining({ nome: 'Dra. Ana Souza', sala: 'Sala 2', especialidadeIds: [7], duracaoPadraoMinutos: 30 }));
  });

  it('desativar pela linha pede o motivo antes de chamar o servidor', () => {
    const f = TestBed.createComponent(Cadastros);
    f.detectChanges();
    http.expectOne(`${API}/equipe`).flush([]);
    http.expectOne(`${API}/profissionais/opcoes`).flush({ cores: [], duracoes: [15, 20, 30, 40, 60], salas: [] });
    const prof = { id: 3, nome: 'Dr. Bruno Lima', registro: null, duracaoPadraoMinutos: 30, cor: '#2563eb', ativo: true, usuarioId: null, usuarioNome: null, especialidades: [], sala: null };
    http.expectOne(r => r.url === `${API}/profissionais`).flush([prof]);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    http.expectOne(r => r.url === `${API}/especialidades`).flush([]);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('a[href="/grade?profissional=3"]')?.textContent).toContain('Ver grade');
    (el.querySelector('#desativar-3') as HTMLButtonElement).click(); f.detectChanges();
    const botao = el.querySelector('.desativar-prof .btn-perigo') as HTMLButtonElement;
    expect(botao.disabled).toBeTrue();
    (el.querySelector('#motivo-3-afastado') as HTMLInputElement).click(); f.detectChanges();
    expect(botao.disabled).toBeFalse();
    botao.click();
    const req = http.expectOne(`${API}/profissionais/3/desativar`);
    expect(req.request.body).toEqual({ motivo: 'afastado' });
  });
});
