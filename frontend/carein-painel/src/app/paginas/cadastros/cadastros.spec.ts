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
});
