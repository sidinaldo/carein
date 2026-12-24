import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { provideZonelessChangeDetection } from '@angular/core';
import { OperadorPagina } from './operador';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { interceptorToken } from '../../nucleo/seguranca/interceptor-token';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { API } from '../../nucleo/api-base';
import { sugerirEndereco } from './nova-clinica';

describe('OperadorPagina', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    sessionStorage.clear(); localStorage.clear();
    TestBed.configureTestingModule({
      imports: [OperadorPagina],
      providers: [provideZonelessChangeDetection(), provideRouter([{ path: '**', children: [] }]),
        provideHttpClient(withInterceptors([interceptorToken])), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('manda a chave só no cabeçalho, nunca o token da clínica, e não guarda a chave no navegador', async () => {
    spyOnProperty(TestBed.inject(AuthServico), 'token', 'get').and.returnValue('token-da-clinica');
    const f = TestBed.createComponent(OperadorPagina);
    f.componentInstance.chaveDigitada.set('chave-secreta-do-operador');
    f.componentInstance.entrar();
    const r = http.expectOne(`${API}/admin/operador/clinicas`);
    expect(r.request.headers.get('X-Chave-Admin')).toBe('chave-secreta-do-operador');
    expect(r.request.headers.has('Authorization')).toBeFalse();
    expect(r.request.urlWithParams).not.toContain('chave-secreta');
    r.flush([]);
    const planos = http.expectOne(`${API}/admin/operador/planos`);
    expect(planos.request.headers.get('X-Chave-Admin')).toBe('chave-secreta-do-operador');
    planos.flush([]);
    http.expectOne(`${API}/admin/operador/pedidos`).flush([]);
    expect(JSON.stringify({ ...localStorage })).not.toContain('chave-secreta');
    expect(JSON.stringify({ ...sessionStorage })).not.toContain('chave-secreta');
    expect(f.componentInstance.chaveDigitada()).toBe('');
  });

  it('chave errada esquece a chave e volta ao pedido, sem mandar para o login da clínica', async () => {
    const f = TestBed.createComponent(OperadorPagina);
    f.componentInstance.chaveDigitada.set('errada');
    f.componentInstance.entrar();
    http.expectOne(`${API}/admin/operador/clinicas`).flush({ erro: 'Chave inválida.' }, { status: 401, statusText: 'Unauthorized' });
    http.match(`${API}/admin/operador/planos`).forEach(r => r.flush({ erro: 'Chave inválida.' }, { status: 401, statusText: 'Unauthorized' }));
    http.match(`${API}/admin/operador/pedidos`).forEach(r => r.flush({ erro: 'Chave inválida.' }, { status: 401, statusText: 'Unauthorized' }));
    expect(TestBed.inject(OperadorServico).temChave()).toBeFalse();
    await f.whenStable();
    expect((f.nativeElement as HTMLElement).querySelector('[role=alert]')!.textContent).toBe('Chave não aceita. Confira e digite de novo.');
  });

  it('Entrar com a chave vazia mostra o erro no campo, e digitar o apaga', async () => {
    const f = TestBed.createComponent(OperadorPagina);
    await f.whenStable();
    const el = f.nativeElement as HTMLElement, campo = el.querySelector<HTMLInputElement>('#chave')!;
    el.querySelector<HTMLButtonElement>('button[type=submit]')!.click(); await f.whenStable();
    const erro = el.querySelector('[role=alert]')!;
    expect(erro.textContent).toContain('Digite a chave do operador');
    expect(campo.getAttribute('aria-invalid')).toBe('true');
    expect(campo.getAttribute('aria-describedby')).toBe(`${erro.id} chave-dica`);
    campo.value = 'x'; campo.dispatchEvent(new Event('input')); await f.whenStable();
    expect(el.querySelector('[role=alert]')).toBeNull();
    const olho = el.querySelector<HTMLButtonElement>('[aria-label="Mostrar a chave"]')!;
    olho.click(); await f.whenStable();
    expect(campo.type).toBe('text');
    expect(olho.getAttribute('aria-label')).toBe('Ocultar a chave');
  });

  it('recarregar pede a chave de novo e devolve à mesma aba; a chave nunca vai na URL', async () => {
    const { clicar } = await entrar();
    await clicar('Planos');
    const router = TestBed.inject(Router);
    expect(router.url).toBe('/?aba=planos');
    TestBed.inject(OperadorServico).esquecer();
    TestBed.inject(ActivatedRoute).snapshot = { queryParamMap: convertToParamMap({ aba: 'planos' }) } as never;
    const g = TestBed.createComponent(OperadorPagina);
    await g.whenStable();
    expect((g.nativeElement as HTMLElement).textContent).toContain('você volta para a aba Planos');
    g.componentInstance.chaveDigitada.set('chave'); g.componentInstance.entrar(); listas(); await g.whenStable();
    expect(g.componentInstance.aba()).toBe('planos');
  });

  // ---- com a chave aceita
  const whatsapp = { numeros: 4, conectados: 4, limite: 5, oficialLiberado: false, alertasCriticos: 2, limiteDoPlano: 3, limiteProprio: true, oficialDoPlano: false, oficialAParte: false };
  const resumo = { plano: 'Piloto', codigo: 'piloto', gratuito: true, estado: 'piloto', venceEm: null, enviaAutomatico: true, avisar: false };
  const clinica = { demonstracao: false, ativacao: { etapa: 'ativa', paradaHaDias: null, primeiraMensagemEm: '2026-12-03 10:00', diasAteMensagem: 2, atencao: [] as string[] }, id: 7, nome: 'Clínica Sol', slug: 'sol', bloqueada: false, bloqueadaEm: null, motivoBloqueio: null, criadaEm: '2026-12-01 10:00',
    usuarios: 1, convitesPendentes: 0, ultimoAcessoEm: null, whatsapp, plano: resumo };
  const plano = (id: number, codigo: string, clinicas: number) => ({ id, codigo, nome: codigo, descricao: null, gratuito: codigo === 'piloto',
    precoMensalCentavos: codigo === 'piloto' ? null : 14900, whatsappOficial: false, limiteConexoes: 3, ativo: true, clinicas, limiteProfissionais: null,
    profissionaisIncluidos: null, precoProfissionalAdicionalCentavos: null, precoAnualParcelaCentavos: null, precoAnualProfissionalAdicionalCentavos: null, visivelNaVenda: true });
  const detalhe = { clinica, fusoHorario: 'America/Fortaleza', portalAtivo: false, usuarios: [], conexoes: [], ultimosEventosDoOperador: [],
    metricas: { de: '2026-11-23', ate: '2026-12-23', consultas: 0, taxaDeConfirmacao: null, taxaDeFalta: null, lembretesEnviados: 0, lembretesNaoSairam: 0, vagasReaproveitadas: 0, vagasAbertas: 0 } };
  const previa = { mudancas: [{ item: 'Plano', antes: 'Piloto', depois: 'Consultório' }], avisos: ['A cobrança está desligada no CareIn.'],
    acima: [{ clinicaId: 7, clinica: 'Clínica Sol', motivos: ['Usa 4 números e o limite passa a 1.'] }] };

  const pedido = { id: 5, clinicaId: 7, clinica: 'Clínica Sol', planoAtual: 'Piloto', planoId: 2, plano: 'Consultório', valorMensalCentavos: 14900, profissionaisAtivos: 1,
    quem: 'Ana', email: 'ana@exemplo.com', observacao: 'Começar em janeiro', situacao: 'pendente', criadoEm: '2026-12-23 09:00', resolvidoEm: null, resposta: null };
  let pedidos: unknown[] = [];
  beforeEach(() => { pedidos = []; });

  function listas() {
    http.expectOne(`${API}/admin/operador/clinicas`).flush([clinica]);
    http.expectOne(`${API}/admin/operador/planos`).flush([plano(1, 'piloto', 1), plano(2, 'consultorio', 3)]);
    http.expectOne(`${API}/admin/operador/pedidos`).flush(pedidos);
  }
  async function entrar() {
    const f = TestBed.createComponent(OperadorPagina);
    f.componentInstance.chaveDigitada.set('chave');
    f.componentInstance.entrar();
    listas();
    await f.whenStable();
    const el = f.nativeElement as HTMLElement;
    const botao = (texto: string, dentro: ParentNode = el) =>
      [...dentro.querySelectorAll('button')].find(b => b.textContent!.trim().startsWith(texto)) as HTMLButtonElement;
    const clicar = async (texto: string, dentro?: ParentNode) => { botao(texto, dentro).click(); await f.whenStable(); };
    const abrir = async () => { await clicar('Clínica Sol'); http.expectOne(`${API}/admin/operador/clinicas/7`).flush(detalhe); await f.whenStable(); };
    return { f, el, botao, clicar, abrir };
  }
  async function digitar(f: { whenStable(): Promise<unknown> }, el: HTMLElement, id: string, v: string) {
    const c = el.querySelector<HTMLInputElement>(`#${id}`)!;
    c.value = v; c.dispatchEvent(new Event('input')); await f.whenStable();
  }

  it('trocar o plano mostra antes o que muda e só salva depois de confirmar', async () => {
    const { f, el, clicar, abrir } = await entrar();
    await abrir();
    const s = el.querySelector<HTMLSelectElement>('#plano-clinica')!;
    s.selectedIndex = 1; s.dispatchEvent(new Event('change')); await f.whenStable();
    await clicar('Ver o que muda');
    const v = http.expectOne(`${API}/admin/operador/clinicas/7/plano/previa`);
    expect(v.request.body).toEqual({ planoId: 2, pilotoAte: null });
    v.flush(previa); await f.whenStable();
    expect(el.querySelector('app-previa-plano')!.textContent).toContain('Usa 4 números e o limite passa a 1.');
    await clicar('Trocar plano mesmo assim');
    const r = http.expectOne(`${API}/admin/operador/clinicas/7/plano`);
    expect(r.request.body).toEqual({ planoId: 2, pilotoAte: null, confirmarExcedente: true });
    r.flush(resumo);
    listas(); http.expectOne(`${API}/admin/operador/clinicas/7`).flush(detalhe);
  });

  it('editar um plano com clínicas passa pela prévia; se nada mudou, salva direto', async () => {
    const { f, el, clicar } = await entrar();
    await clicar('Planos');
    const editar = el.querySelector<HTMLButtonElement>('[aria-label="Editar plano consultorio"]')!;
    editar.click(); await f.whenStable();
    await clicar('Salvar plano', el.querySelector('app-planos-operador')!);
    http.expectOne(`${API}/admin/operador/planos/2/previa`).flush({ mudancas: [], avisos: [], acima: [] });
    http.expectOne(`${API}/admin/operador/planos/2`).flush(plano(2, 'consultorio', 3));
    listas(); await f.whenStable();
    editar.click(); await f.whenStable();
    await clicar('Salvar plano', el.querySelector('app-planos-operador')!);
    http.expectOne(`${API}/admin/operador/planos/2/previa`).flush(previa); await f.whenStable();
    http.expectNone(`${API}/admin/operador/planos/2`);
    await clicar('Salvar plano mesmo assim');
    const r = http.expectOne(`${API}/admin/operador/planos/2`);
    expect(r.request.body.confirmarExcedente).toBeTrue();
    r.flush(plano(2, 'consultorio', 3)); listas();
  });

  it('pedido de plano: atender mostra a prévia e troca o plano; recusar pede motivo', async () => {
    pedidos = [pedido];
    const { f, el, clicar, botao } = await entrar();
    expect(el.querySelector('#aba-pedidos')!.textContent).toContain('1');
    await clicar('Pedidos');
    const aba = el.querySelector('app-pedidos-operador')!;
    expect(aba.textContent).toContain('Começar em janeiro');
    await clicar('Recusar…', aba);
    expect(botao('Recusar pedido', aba).disabled).toBeTrue();
    await digitar(f, el, 'motivo-recusa', 'Combinado por telefone');
    await clicar('Recusar pedido', aba);
    const x = http.expectOne(`${API}/admin/operador/pedidos/5/recusa`);
    expect(x.request.body).toEqual({ motivo: 'Combinado por telefone' });
    x.flush(null); listas(); await f.whenStable();
    await clicar('Ver o que muda', aba);
    http.expectOne(`${API}/admin/operador/clinicas/7/plano/previa`).flush(previa); await f.whenStable();
    await clicar('Trocar plano mesmo assim', aba);
    const r = http.expectOne(`${API}/admin/operador/clinicas/7/plano`);
    expect(r.request.body).toEqual({ planoId: 2, pilotoAte: null, confirmarExcedente: true });
    pedidos = [{ ...pedido, situacao: 'atendido', resolvidoEm: '2026-12-23 10:00' }];
    r.flush(resumo); listas(); await f.whenStable();
    expect(aba.textContent).toContain('Nenhum pedido pendente');
    expect(aba.textContent).toContain('Atendido');
  });

  it('ativação: filtra quem está travado, busca sem acento e marca demonstração', async () => {
    const { f, el, clicar, abrir } = await entrar();
    f.componentInstance.clinicas.set([clinica as never,
      { ...clinica, id: 8, nome: 'Ótica São José', slug: 'otica', ativacao: { etapa: 'whatsapp', paradaHaDias: 10, primeiraMensagemEm: null, diasAteMensagem: null, atencao: ['whatsapp'] } } as never]);
    await f.whenStable();
    const linhas = () => [...el.querySelectorAll('.nome-clinica')].map(x => x.textContent);
    expect(el.textContent).toContain('há 10 dias');
    expect(el.textContent).toContain('1ª mensagem em 2 dias');
    expect(el.textContent).toContain('Já enviou');
    expect(el.textContent).not.toContain('Enviando');
    expect(el.querySelectorAll('.filtro').length).toBe(1);
    await clicar('Nunca conectou o WhatsApp');
    expect(linhas()).toEqual(['Ótica São José']);
    const b = el.querySelector<HTMLInputElement>('[aria-label="Buscar clínica"]')!;
    b.value = 'sol'; b.dispatchEvent(new Event('input')); await f.whenStable();
    expect(el.textContent).toContain('Nenhuma clínica com esse filtro.');
    await clicar('Mostrar todas');
    b.value = 'otica sao'; b.dispatchEvent(new Event('input')); await f.whenStable();
    expect(linhas()).toEqual(['Ótica São José']);
    f.componentInstance.limparFiltros(); await f.whenStable();
    await abrir();
    await clicar('Marcar como demonstração');
    const r = http.expectOne(`${API}/admin/operador/clinicas/7/demonstracao`);
    expect(r.request.body).toEqual({ demonstracao: true });
    r.flush({ ...clinica, demonstracao: true }); listas(); http.expectOne(`${API}/admin/operador/clinicas/7`).flush(detalhe);
  });

  it('desconto: mostra quanto fica antes de dar, e encerra com confirmação', async () => {
    const { f, el, botao, clicar, abrir } = await entrar();
    await abrir();
    await clicar('Dar desconto…');
    const por = (id: string, v: string) => { const i = el.querySelector<HTMLInputElement>('#' + id)!; i.value = v; i.dispatchEvent(new Event('input')); };
    // O botão desabilitado diz o que falta, na ordem dos campos.
    expect(el.querySelector('#desc-falta')!.textContent).toBe('Para continuar: informe o desconto.');
    por('desc-pct', '20'); por('desc-n', '3'); await f.whenStable();
    expect(el.querySelector('#desc-falta')!.textContent).toBe('Para continuar: informe o motivo.');
    expect(el.querySelector('label[for=desc-motivo]')!.textContent).toBe('Motivo (obrigatório, só você vê)');
    expect(botao('Ver quanto fica').disabled).toBeTrue();
    por('desc-motivo', 'Fundador'); await f.whenStable();
    expect(el.querySelector('#desc-falta')).toBeNull();
    await clicar('Ver quanto fica');
    http.expectOne(`${API}/admin/operador/clinicas/7/desconto/previa`).flush({ linhas: ['Desconto de 20% nas próximas 3 cobranças.'], planoSimuladoId: 2,
      planos: [{ id: 2, nome: 'Consultório', valorMensalCentavos: 14900 }, { id: 3, nome: 'Clínica', valorMensalCentavos: 24900 }] });
    await f.whenStable();
    // Trocar o plano da simulação só refaz a prévia: nada é gravado.
    const s = el.querySelector<HTMLSelectElement>('#desc-plano')!;
    s.selectedIndex = 1; s.dispatchEvent(new Event('change'));
    const sim = http.expectOne(`${API}/admin/operador/clinicas/7/desconto/previa`);
    expect(sim.request.body.planoParaSimular).toBe(3);
    sim.flush({ linhas: ['Desconto de 20% nas próximas 3 cobranças.', 'De R$ 249,00 por R$ 199,20.'], planoSimuladoId: 3, planos: [{ id: 3, nome: 'Clínica', valorMensalCentavos: 24900 }] });
    await f.whenStable();
    expect(el.textContent).toContain('199,20');
    expect(el.textContent).toContain('Desconto de 20% nas próximas 3 cobranças.');
    await clicar('Dar desconto');
    const r = http.expectOne(`${API}/admin/operador/clinicas/7/desconto`);
    expect(r.request.body).toEqual({ percentual: 20, cobrancas: 3, motivo: 'Fundador' });
    const desconto = { percentual: 20, total: 3, restantes: 2, motivo: 'Fundador', criadoEm: '2026-12-23 10:00', texto: 'Texto pronto.' };
    r.flush(desconto); listas(); http.expectOne(`${API}/admin/operador/clinicas/7`).flush({ ...detalhe, desconto });
    await f.whenStable();
    expect(el.textContent).toContain('faltam 2 cobranças de 3');
    await clicar('Encerrar desconto…');
    await clicar('Encerrar desconto');
    const e = http.expectOne(`${API}/admin/operador/clinicas/7/desconto`);
    expect(e.request.method).toBe('DELETE');
    e.flush(null); listas(); http.expectOne(`${API}/admin/operador/clinicas/7`).flush(detalhe);
    await f.whenStable();
    expect(el.textContent).toContain('Sem desconto.');
  });

  it('o limite próprio pede motivo e pode voltar ao do plano', async () => {
    const { f, el, botao, clicar, abrir } = await entrar();
    await abrir();
    expect(el.textContent).toContain('Limite do plano: 3 números.');
    await clicar('Mudar limite');
    expect(botao('Salvar limite').disabled).toBeTrue();
    await digitar(f, el, 'limite-proprio', '8'); await digitar(f, el, 'motivo-limite', 'Duas unidades');
    await clicar('Salvar limite');
    const r = http.expectOne(`${API}/admin/clinicas/7/limite-conexoes`);
    expect(r.request.body).toEqual({ limite: 8, motivo: 'Duas unidades' });
    r.flush({ limite: 8, emUso: 4, doPlano: false }); listas(); http.expectOne(`${API}/admin/operador/clinicas/7`).flush(detalhe); await f.whenStable();
    await clicar('Voltar ao do plano (3)');
    const v = http.expectOne(`${API}/admin/clinicas/7/limite-conexoes`);
    expect(v.request.body).toEqual({ voltarAoPlano: true });
    v.flush({ erro: 'A clínica já tem 4 números.' }, { status: 409, statusText: 'Conflict' });
  });

  it('clínica nova: sugere o endereço, abre o detalhe e mostra o link do dono', async () => {
    const { f, el, clicar, botao } = await entrar();
    await clicar('Nova clínica');
    await digitar(f, el, 'nc-nome', 'Clínica São José'); await digitar(f, el, 'nc-dono', 'Ana'); await digitar(f, el, 'nc-email', 'ana@exemplo.com');
    expect(el.querySelector<HTMLInputElement>('#nc-slug')!.value).toBe('clinica-sao-jose');
    http.expectOne(`${API}/admin/operador/modelos`).flush([{ tipo: 'odontologia', nome: 'Odontologia', descricao: '', pedeAreas: false, ehArea: true }]);
    await f.whenStable();
    // Sem o tipo não cria, e o motivo está escrito perto do botão.
    expect(botao('Criar clínica').disabled).toBeTrue();
    expect(el.textContent).toContain('Para criar clínica: Escolha o tipo de clínica.');
    el.querySelector<HTMLInputElement>('#tipo-odontologia')!.click(); await f.whenStable();
    http.expectOne(r => r.url === `${API}/admin/operador/modelos/previa` && r.params.get('tipo') === 'odontologia' && r.headers.has('X-Chave-Admin'))
      .flush({ especialidades: ['Ortodontia'], tiposConsulta: [{ nome: 'Limpeza', duracaoMinutos: 40 }] });
    await f.whenStable();
    expect(el.querySelector('.previa-modelo')!.textContent).toContain('Limpeza (40 min)');
    await clicar('Criar clínica');
    const r = http.expectOne(`${API}/admin/clinicas`);
    expect(r.request.body).toEqual({ nome: 'Clínica São José', slug: 'clinica-sao-jose', nomeDono: 'Ana', emailDono: 'ana@exemplo.com', fusoHorario: 'America/Fortaleza', tipo: 'odontologia', areas: [] });
    r.flush({ clinicaId: 7, slug: 'clinica-sao-jose', donoId: 1, conviteToken: 'tok', conviteExpiraEm: '2026-12-30T10:00:00Z' });
    listas(); await f.whenStable();
    http.expectOne(`${API}/admin/operador/clinicas/7`).flush(detalhe); await f.whenStable();
    expect(el.querySelector<HTMLInputElement>('[aria-label="Link do convite"]')!.value).toContain('/convite#tok');
    expect(el.querySelector('.link')!.textContent).toContain('30/12/2026');
    expect(sugerirEndereco('  Ótica & Visão!  ')).toBe('otica-visao');
  });

  it('nova senha: só o dono com senha tem o botão, e o link aponta para a tela certa', async () => {
    const { f, el, clicar } = await entrar();
    const u = { ativo: true, convitePendente: false, conviteExpiraEm: null, ultimoAcessoEm: null, email: 'x@exemplo.com' };
    const comEquipe = { ...detalhe, usuarios: [{ ...u, id: 1, nome: 'Ana', papel: 'dono' }, { ...u, id: 2, nome: 'Rita', papel: 'recepcionista' },
      { ...u, id: 3, nome: 'Davi', papel: 'dono', convitePendente: true }] };
    await clicar('Clínica Sol'); http.expectOne(`${API}/admin/operador/clinicas/7`).flush(comEquipe); await f.whenStable();
    expect([...el.querySelectorAll('button')].filter(b => b.textContent!.includes('Gerar nova senha')).length).toBe(1);
    await clicar('Gerar nova senha');
    http.expectOne(`${API}/admin/operador/clinicas/7/usuarios/1/nova-senha`).flush({ usuarioId: 1, token: 'tok', expiraEm: '2026-12-24 11:46' });
    listas(); http.expectOne(`${API}/admin/operador/clinicas/7`).flush(comEquipe); await f.whenStable();
    expect(el.querySelector<HTMLInputElement>('[aria-label="Link de nova senha"]')!.value).toContain('/nova-senha#tok');
    expect(el.querySelector('.link')!.textContent).toContain('24/12/2026 11:46');
  });

  it('alertas e documentos só buscam ao abrir a aba, e publicar pede confirmação', async () => {
    const { f, el, clicar } = await entrar();
    await clicar('Alertas');
    http.expectOne(`${API}/admin/whatsapp/alertas`).flush({ criticos: [{ clinicaId: 7, clinica: 'Clínica Sol', conexaoId: 1, conexao: 'Recepção', titulo: 'Número bloqueado', detalhe: null, em: '2026-12-23 09:00' }], soLid: [] });
    await f.whenStable();
    expect(el.querySelector('app-alertas-operador')!.textContent).toContain('Número bloqueado');
    await clicar('Documentos legais');
    http.expectOne(`${API}/admin/documentos-legais`).flush([]); await f.whenStable();
    el.querySelector<HTMLButtonElement>('[aria-label="Publicar versão nova de Termos de uso"]')!.click(); await f.whenStable();
    await digitar(f, el, 'doc-versao', '1.0'); await digitar(f, el, 'doc-texto', 'Texto dos termos.');
    await clicar('Publicar…');
    http.expectNone(r => r.method === 'POST');
    await clicar('Publicar para todos');
    const r = http.expectOne(x => x.method === 'POST');
    expect(r.request.body).toEqual({ tipo: 'termos_uso', versao: '1.0', titulo: 'Termos de uso', conteudo: 'Texto dos termos.' });
    r.flush({}); http.expectOne(`${API}/admin/documentos-legais`).flush([]);
  });
});
