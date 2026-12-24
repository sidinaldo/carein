import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { Pacientes } from './pacientes';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { API } from '../../nucleo/api-base';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { ToastServico } from '../../nucleo/toast/toast.servico';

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

  it('filtros Vêm hoje e Com faltas pedem ao servidor; WhatsApp na linha abre a conversa pelo telefone', () => {
    configurar({}, ['ver_pacientes', 'atender_conversas']);
    spyOn(window, 'matchMedia').and.returnValue({ matches: false } as MediaQueryList);
    const f = TestBed.createComponent(Pacientes);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/pacientes`).flush([
      { id: 4, nome: 'Ana Antes', telefone: '(84) 98888-7777', dataNascimento: null, ativo: true, proxima: null, proximaProfissional: null, faltas: 2, hoje: false }]);
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('.whats-linha')?.getAttribute('href')).toBe('/conversas?busca=84988887777');
    const faltosos = [...el.querySelectorAll('.filtros-pac button')].find(b => b.textContent?.trim() === 'Com faltas') as HTMLButtonElement;
    faltosos.click(); f.detectChanges();
    const req = http.expectOne(r => r.url === `${API}/pacientes`);
    expect(req.request.params.get('filtro')).toBe('faltosos');
    req.flush([]);
    f.detectChanges();
    expect(el.querySelector('.estado-vazio')?.textContent).toContain('Nenhum paciente com falta');
    expect(faltosos.getAttribute('aria-pressed')).toBe('true');
  });

  it('abre com contexto: quem vem hoje no topo, próxima consulta e faltas, e a ficha do primeiro no computador', () => {
    configurar({}, ['ver_pacientes']);
    spyOn(window, 'matchMedia').and.returnValue({ matches: true } as MediaQueryList);
    const f = TestBed.createComponent(Pacientes);
    f.detectChanges();
    const hoje = new Date(); const iso = `${hoje.getFullYear()}-${String(hoje.getMonth() + 1).padStart(2, '0')}-${String(hoje.getDate()).padStart(2, '0')}`;
    http.expectOne(r => r.url === `${API}/pacientes`).flush([
      { id: 9, nome: 'Zuleica Hoje', telefone: null, dataNascimento: null, ativo: true, proxima: `${iso}T15:00`, proximaProfissional: 'Dra. Lia', faltas: 0, hoje: true },
      { id: 4, nome: 'Ana Antes', telefone: null, dataNascimento: null, ativo: true, proxima: null, proximaProfissional: null, faltas: 2, hoje: false }
    ]);
    http.expectOne(`${API}/pacientes/9`).flush({ paciente: { id: 9, nome: 'Zuleica Hoje', telefone: null, email: null, dataNascimento: null, cpf: null,
      observacao: null, ativo: true, criadoEm: '2026-12-17T08:00' }, consultas: [], conversas: [] });
    f.detectChanges();
    http.match(r => r.url.includes('/privacidade')).forEach(r => r.flush({ naoQuerMensagem: false, historico: [], solicitacoes: [], podeAnonimizar: false, motivoNaoAnonimiza: null }));
    const el = f.nativeElement as HTMLElement;
    expect([...el.querySelectorAll('.grupo-lista')].map(g => g.textContent?.trim())).toEqual(['Vêm hoje', 'Todos os pacientes']);
    expect(el.querySelector('.proxima.hoje')?.textContent).toContain('Hoje às 15:00 · Dra. Lia');
    expect(el.querySelector('.faltas')?.textContent).toContain('2 faltas');
    expect(el.textContent).not.toContain('Escolha um paciente na lista');
  });

  describe('sistema de formulários', () => {
    const ficha = {
      paciente: { id: 7, nome: 'Júlia Souza', telefone: '(84) 98888-7777', email: null, dataNascimento: null, cpf: null,
        observacao: null, ativo: true, criadoEm: '2026-12-17T08:00' },
      consultas: [], conversas: []
    };

    async function editando() {
      configurar({ id: '7' }, ['ver_pacientes', 'gerenciar_pacientes']);
      const f = TestBed.createComponent(Pacientes);
      f.detectChanges();
      http.expectOne(`${API}/pacientes/7`).flush(ficha);
      http.expectOne(r => r.url === `${API}/pacientes`).flush([]);
      f.detectChanges();
      http.match(`${API}/pacientes/7/privacidade`).forEach(r => r.flush({ naoQuerMensagem: false, historico: [], solicitacoes: [], podeAnonimizar: false, motivoNaoAnonimiza: null }));
      f.componentInstance.editar();
      f.detectChanges();
      return f;
    }

    it('Salvar só acende quando algo mudou, e o estado aparece escrito', async () => {
      const f = await editando();
      const el = f.nativeElement as HTMLElement;
      const salvar = () => el.querySelector<HTMLButtonElement>('app-acoes-formulario button[type=submit]')!;
      expect(salvar().disabled).toBeTrue();
      expect(el.querySelector('.estado-form')!.textContent).toContain('Nada alterado');
      f.componentInstance.campo('observacao', 'prefere manhã');
      f.detectChanges();
      expect(salvar().disabled).toBeFalse();
      expect(el.querySelector('.estado-form')!.textContent).toContain('Alterações não salvas');
      expect(f.componentInstance.temAlteracoes()).toBeTrue();
      // Voltando ao valor de antes, não há o que salvar.
      f.componentInstance.campo('observacao', '');
      f.detectChanges();
      expect(salvar().disabled).toBeTrue();
    });

    it('telefone inválido: o erro fica só no campo, com o foco, e nada vai ao servidor', async () => {
      const f = await editando();
      const el = f.nativeElement as HTMLElement;
      document.body.appendChild(el);
      f.componentInstance.campo('telefone', '123');
      f.componentInstance.salvar();
      f.detectChanges();
      http.expectNone(r => r.method !== 'GET');
      expect(el.querySelectorAll('.erro-campo').length).toBe(1);
      expect(el.querySelector('#pfone-erro')!.textContent).toContain('Falta número');
      expect(document.activeElement?.id).toBe('pfone');
      expect(TestBed.inject(ToastServico).toasts().length).toBe(0);
    });

    it('trocar de paciente com alteração pergunta antes; "Continuar editando" mantém o formulário', async () => {
      const f = await editando();
      f.componentInstance.campo('nome', 'Júlia S. Souza');
      const dialogo = TestBed.inject(DialogoServico);
      const troca = f.componentInstance.escolher(9);
      expect(dialogo.atual()?.titulo).toBe('Sair sem salvar?');
      dialogo.responder(false);
      await troca;
      expect(f.componentInstance.form()?.nome).toBe('Júlia S. Souza');
      http.expectNone(`${API}/pacientes/9`);
    });

    it('cadastro novo vindo da conversa já pode ser salvo (o que veio preenchido conta)', () => {
      configurar({ novo: '1', nome: 'Maria', telefone: '(84) 98888-7777' }, ['ver_pacientes', 'gerenciar_pacientes']);
      const f = TestBed.createComponent(Pacientes);
      f.detectChanges();
      http.expectOne(r => r.url === `${API}/pacientes`).flush([]);
      f.detectChanges();
      const el = f.nativeElement as HTMLElement;
      const salvar = el.querySelector<HTMLButtonElement>('app-acoes-formulario button[type=submit]')!;
      expect(salvar.disabled).toBeFalse();
      expect(salvar.textContent).toContain('Cadastrar paciente');
    });
  });
});
