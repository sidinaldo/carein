import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { Pacientes } from './pacientes';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { API } from '../../nucleo/api-base';

/** A tela de pacientes só desenha o que o servidor manda: a busca vai inteira para a API, e o
 *  cadastro novo pode vir já preenchido da conversa do WhatsApp. */
describe('Pacientes', () => {
  let http: HttpTestingController;

  function configurar(query: Record<string, string>, gestos: string[]) {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }]
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthServico).usuario.set({ id: 1, nome: 'Rita', email: 'r@x', papel: 'recepcionista', permissoes: gestos } as never);
  }
  afterEach(() => http.verify());

  it('busca no servidor e abre a ficha com as conversas do mesmo número', () => {
    configurar({}, ['ver_pacientes', 'gerenciar_pacientes']);
    const f = TestBed.createComponent(Pacientes);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/pacientes` && r.params.get('busca') === '').flush([]);

    const c = f.componentInstance;
    c.busca.set('julia');
    c.buscar();
    http.expectOne(r => r.url === `${API}/pacientes` && r.params.get('busca') === 'julia')
      .flush([{ id: 7, nome: 'Júlia Souza', telefone: '(84) 98888-7777', dataNascimento: null, ativo: true }]);
    c.abrir(7);
    http.expectOne(`${API}/pacientes/7`).flush({
      paciente: { id: 7, nome: 'Júlia Souza', telefone: '(84) 98888-7777', email: null, dataNascimento: '1990-05-20', cpf: null,
        observacao: null, ativo: true, criadoEm: '2026-12-17T08:00' },
      consultas: [{ id: 1, inicio: '2030-03-11T09:00', profissionalNome: 'Dra. Ana', estado: 'confirmada', encaixe: false }],
      conversas: [{ id: 3, conexaoNome: 'Recepção', ultimaMensagemEm: '2026-12-17T10:00:00Z' }]
    });
    f.detectChanges();
    http.expectOne(`${API}/pacientes/7/privacidade`).flush({
      naoQuerMensagem: true, historico: [{ acao: 'nao_quer_mensagem', motivo: null, usuario: 'Rita', quando: '2026-12-17 09:00' }],
      solicitacoes: [], podeAnonimizar: false, motivoNaoAnonimiza: null
    });
    f.detectChanges();
    const texto: string = f.nativeElement.textContent;
    expect(texto).toContain('pediu para não receber');
    expect(texto).toContain('Júlia Souza');
    expect(texto).toContain('11/03/2030');
    expect(texto).toContain('09:00 · Dra. Ana');
    expect(texto).toContain('Confirmada');
    expect(texto).toContain('Conversas no WhatsApp');
  });

  it('cadastro vindo da conversa chega preenchido e manda vazio como nulo', () => {
    configurar({ novo: '1', telefone: '(84) 98888-7777', nome: 'Ju' }, ['ver_pacientes', 'gerenciar_pacientes']);
    const f = TestBed.createComponent(Pacientes);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/pacientes`).flush([]);
    const c = f.componentInstance;
    expect(c.form()?.telefone).toBe('(84) 98888-7777');
    c.campo('nome', 'Júlia Souza');
    c.salvar();
    const req = http.expectOne(r => r.url === `${API}/pacientes` && r.method === 'POST');
    expect(req.request.body).toEqual({ nome: 'Júlia Souza', telefone: '(84) 98888-7777', email: null, dataNascimento: null,
      cpf: null, observacao: null, ativo: null });
  });

  it('quem só vê pacientes não ganha botão de cadastrar', () => {
    configurar({}, ['ver_pacientes']);
    const f = TestBed.createComponent(Pacientes);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/pacientes`).flush([]);
    f.detectChanges();
    expect(f.nativeElement.textContent).not.toContain('Novo paciente');
  });
});
