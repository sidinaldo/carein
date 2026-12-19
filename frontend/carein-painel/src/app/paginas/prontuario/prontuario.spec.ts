import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { ProntuarioPagina } from './prontuario';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { Prontuario, RegistroClinico } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** O prontuário: mostra o que o servidor manda, só os botões liberados, e o alerta de integridade. */
describe('Prontuário', () => {
  let http: HttpTestingController;

  function abrir(gestos: string[]) {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: new Map([['id', '7']]) } } }]
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthServico).usuario.set({ id: 1, nome: 'Ana', email: 'a@x', papel: 'medico', permissoes: gestos } as never);
    const f = TestBed.createComponent(ProntuarioPagina);
    f.detectChanges();
    return f;
  }
  afterEach(() => { http?.verify(); http = undefined as never; });

  const reg: RegistroClinico = {
    id: 1, tipo: 'evolucao', estado: 'assinado', consultaId: null, consulta: null, autor: 'Ana', profissional: 'Dra. Ana',
    criadoEm: '2026-12-17 09:00', assinadoEm: '2026-12-17 09:10', texto: 'Cefaleia há 3 dias.', modelo: null, respostas: null,
    integridadeOk: true, podeEditar: false, podeAssinar: false, podeAdendar: true,
    adendos: [{ id: 2, tipo: 'adendo', estado: 'assinado', consultaId: null, consulta: null, autor: 'Beto', profissional: 'Dr. Beto',
      criadoEm: '2026-12-17 10:00', assinadoEm: '2026-12-17 10:00', texto: 'Exame normal.', modelo: null, respostas: null,
      integridadeOk: true, podeEditar: false, podeAssinar: false, podeAdendar: false, adendos: [] }]
  };
  const pront: Prontuario = { pacienteId: 7, paciente: 'Joana', nascimento: null, registros: [reg], documentos: [], consultas: [], modelos: [] };

  it('mostra registro assinado com adendo, sem editar e com o botão de adendo do servidor', async () => {
    const f = abrir(['ler_prontuario', 'escrever_prontuario']);
    http.expectOne(`${API}/pacientes/7/prontuario`).flush(pront);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    // Recolhido: a primeira linha aparece; o adendo e os botões só ao abrir.
    expect(el.querySelector('.previa-registro')?.textContent).toContain('Cefaleia há 3 dias.');
    expect(el.textContent).not.toContain('Exame normal.');
    (el.querySelector('.topo-botao') as HTMLButtonElement).click(); f.detectChanges();
    expect(el.querySelector('.topo-botao')?.getAttribute('aria-expanded')).toBe('true');
    expect(el.textContent).toContain('Exame normal.');
    const botoes = Array.from(el.querySelectorAll('button')).map(b => b.textContent?.trim());
    expect(botoes).toContain('Adendo');
    expect(botoes).not.toContain('Editar');
    expect(botoes).not.toContain('Assinar');
  });

  it('linha do tempo filtra por tipo e profissional; Imprimir abre o que está filtrado e chama a impressão', async () => {
    const f = abrir(['ler_prontuario', 'escrever_prontuario']);
    const anam: RegistroClinico = { ...reg, id: 3, tipo: 'anamnese', texto: null, profissional: 'Dr. Beto', adendos: [], respostas: [] };
    const rasc: RegistroClinico = { ...reg, id: 4, estado: 'rascunho', texto: 'Rascunho.', adendos: [] };
    http.expectOne(`${API}/pacientes/7/prontuario`).flush({ ...pront, registros: [reg, anam, rasc] });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const filtro = (rotulo: string) => [...el.querySelectorAll('.filtros-registros button')].find(b => b.textContent?.trim() === rotulo) as HTMLButtonElement;
    expect(el.querySelectorAll('.linha-do-tempo > .registro').length).toBe(3);
    filtro('Anamneses').click(); f.detectChanges();
    expect(el.querySelectorAll('.linha-do-tempo > .registro').length).toBe(1);
    filtro('Rascunhos').click(); f.detectChanges();
    expect(el.querySelector('.linha-do-tempo > .registro')?.classList).toContain('rascunho');
    filtro('Todos').click(); f.componentInstance.filtroProf.set('Dr. Beto'); f.detectChanges();
    expect(el.querySelectorAll('.linha-do-tempo > .registro').length).toBe(1);
    const imprimir = spyOn(window, 'print');
    f.componentInstance.filtroProf.set(null); f.detectChanges();
    [...el.querySelectorAll('button')].find(b => b.textContent?.trim() === 'Imprimir')!.dispatchEvent(new Event('click'));
    await new Promise(r => setTimeout(r, 80)); f.detectChanges();
    expect(imprimir).toHaveBeenCalled();
    expect(f.componentInstance.todosAbertos()).toBeTrue();
    expect(el.querySelector('.cabecalho-impressao')?.textContent).toContain('3 registros');
  });

  it('abre com o resumo no topo: alergias em destaque e, sem anamnese, "Não informadas"; Novo registro só sob demanda', async () => {
    const f = abrir(['ler_prontuario', 'escrever_prontuario']);
    http.expectOne(`${API}/pacientes/7/prontuario`).flush({ ...pront, resumo: {
      alergias: { tipo: 'alergias', rotulo: 'Alergias', valor: 'Dipirona', origem: 'Anamnese de 10/12/2026 · Dra. Ana' },
      destaques: [{ tipo: 'medicamentos', rotulo: 'Medicamentos em uso', valor: 'Losartana', origem: 'Anamnese de 10/12/2026 · Dra. Ana' }],
      ultimoRegistro: 'Evolução de 17/12/2026 · Dra. Ana', evolucoes: 1, anamneses: 1 } });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const resumo = el.querySelector('.resumo-clinico')!;
    expect(resumo.querySelector('.alergias.tem')?.textContent).toContain('Dipirona');
    expect(resumo.textContent).toContain('Losartana');
    expect(resumo.textContent).toContain('1 evolução · 1 anamnese');
    expect(el.querySelector('#tit-novo')).toBeNull();
    [...el.querySelectorAll('button')].find(b => b.textContent?.trim() === 'Novo registro')!.click(); f.detectChanges();
    expect(el.querySelector('#tit-novo')).not.toBeNull();

    f.componentInstance.dados.set({ ...pront, resumo: { alergias: null, destaques: [], ultimoRegistro: null, evolucoes: 0, anamneses: 0 } });
    f.detectChanges();
    expect(el.querySelector('.alergias.nao-informada')?.textContent).toContain('Não informadas');
  });

  it('avisa quando o texto não confere com a assinatura', async () => {
    const f = abrir(['ler_prontuario']);
    http.expectOne(`${API}/pacientes/7/prontuario`).flush({ ...pront, registros: [{ ...reg, integridadeOk: false, texto: null, adendos: [] }] });
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('não confere com a assinatura');
    // Sem o gesto de escrever: nada de formulário novo.
    expect((f.nativeElement as HTMLElement).textContent).not.toContain('Salvar rascunho');
  });

  it('mostra a recusa do servidor (quem não é profissional)', async () => {
    const f = abrir(['ler_prontuario']);
    http.expectOne(`${API}/pacientes/7/prontuario`).flush({ erro: 'Só quem está cadastrado como profissional ativo da clínica abre o prontuário.' },
      { status: 403, statusText: 'Forbidden' });
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).textContent).toContain('profissional ativo');
  });
  it('descartar rascunho pede confirmação antes de chamar o servidor', async () => {
    const f = abrir(['ler_prontuario', 'escrever_prontuario']);
    const rascunho = { ...reg, estado: 'rascunho', assinadoEm: null, podeEditar: true, podeAssinar: true, podeAdendar: false, adendos: [] };
    http.expectOne(`${API}/pacientes/7/prontuario`).flush({ ...pront, registros: [rascunho] });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const botao = (t: string) => [...el.querySelectorAll('button')].find(b => b.textContent?.trim() === t) as HTMLButtonElement;
    botao('Descartar rascunho').click(); f.detectChanges();
    http.expectNone(r => r.method === 'DELETE');
    expect(el.textContent).toContain('Descartar este rascunho?');
    botao('Sim, descartar').click();
    http.expectOne(r => r.method === 'DELETE').flush(null);
    http.expectOne(`${API}/pacientes/7/prontuario`).flush({ ...pront, registros: [] });
  });
});
