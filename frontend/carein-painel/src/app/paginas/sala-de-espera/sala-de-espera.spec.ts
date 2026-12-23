import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SalaDeEsperaPagina } from './sala-de-espera';
import { ItemSalaDeEspera, SalaDeEspera } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';
import { ToastServico } from '../../nucleo/toast/toast.servico';

/** A sala de espera: três filas e só os botões que o servidor libera. */
describe('Sala de espera', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    localStorage.removeItem('carein.sala.esquecidosVistos');
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http?.verify(); http = undefined as never; });

  const base: ItemSalaDeEspera = {
    consultaId: 1, inicio: '09:00', fim: '09:30', profissionalId: 1, profissional: 'Dra. Ana', cor: '#2563eb', pacienteId: 1,
    paciente: 'Joana Prado', estado: 'agendada', chegouEm: null, chamadoEm: null, atrasoMinutos: 12, esperaMinutos: null,
    podeCheckIn: true, podeDesfazerCheckIn: false, podeChamar: false, podeFinalizar: false
  };
  const sala: SalaDeEspera = {
    data: '2026-12-18', agora: '09:12', atendidas: 3, faltas: 1,
    aChegar: [base],
    naSala: [{ ...base, consultaId: 2, paciente: 'Rita Nunes', estado: 'aguardando', chegouEm: '08:40', atrasoMinutos: null,
      esperaMinutos: 32, podeCheckIn: false, podeDesfazerCheckIn: true, podeChamar: true, podeFinalizar: true }],
    emAtendimento: [{ ...base, consultaId: 3, paciente: 'Caio Lima', estado: 'em_atendimento', chamadoEm: '09:05', atrasoMinutos: null,
      podeCheckIn: false, podeFinalizar: true }]
  };

  function abrir() {
    const f = TestBed.createComponent(SalaDeEsperaPagina);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    return f;
  }

  it('mostra as três filas, o atraso e a espera vindos do servidor', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.textContent).toContain('Atrasado 12 min');
    expect(el.textContent).toContain('Esperando há 32 min');
    expect(el.textContent).toContain('chamado 09:05');
    expect(el.textContent).toContain('3 atendidas · 1 falta');
    expect(el.querySelector('.espera.longa')).not.toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  it('Painel de TV: só busca o endereço ao abrir, e dá para abrir ou copiar', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    http.expectNone(`${API}/sala-de-espera/tvs`);
    const el: HTMLElement = f.nativeElement;
    (el.querySelector('#botao-tv') as HTMLButtonElement).click();
    http.expectOne(`${API}/sala-de-espera/tvs`).flush([{ id: 1, nome: 'TV da recepção', token: 'abc' }, { id: 2, nome: 'TV antiga', token: null }]);
    await f.whenStable(); f.detectChanges();
    const link = el.querySelector<HTMLAnchorElement>('.quadro-tv a.btn')!;
    expect(link.href).toBe(`${location.origin}/tv#t=abc`);
    expect(link.target).toBe('_blank');
    expect(el.querySelectorAll('.linha-tv')[1].textContent).toContain('aparece aqui quando a TV abrir');
    f.componentInstance.fecharTv(); f.detectChanges();
    expect(el.querySelector('.quadro-tv')).toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  it('chamar pede ao servidor e relê a sala', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    const chamar = [...(f.nativeElement as HTMLElement).querySelectorAll('button')].find(b => b.textContent?.trim() === 'Chamar')!;
    chamar.click();
    const req = http.expectOne(`${API}/consultas/2/chamar`);
    expect(req.request.method).toBe('POST');
    req.flush({ id: 2, estado: 'em_atendimento' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });

  it('sem permissão no item, não há botão', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush({
      ...sala, aChegar: [{ ...base, podeCheckIn: false }], naSala: [], emAtendimento: []
    });
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelectorAll('.fila button').length).toBe(0);
    f.componentInstance.ngOnDestroy();
  });
  it('com a trava da clínica, Chamar fica desabilitado e só "Encerrar e chamar" age', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush({
      ...sala, naSala: [{ ...sala.naSala[0], podeChamar: false, chamadaTravada: true, encerraAntes: 'Caio L.' }]
    });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const botao = (t: string) => [...el.querySelectorAll('button')].find(b => b.textContent?.trim() === t)!;
    expect(botao('Chamar').disabled).toBeTrue();
    expect(el.querySelector('#encerra-2')!.textContent).toContain('ainda em atendimento: Caio L.');
    botao('Encerrar e chamar').click();
    http.expectOne(`${API}/consultas/2/encerrar-e-chamar`).flush({ id: 2, estado: 'em_atendimento' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });
  it('com o profissional ocupado, Chamar continua e "Encerrar e chamar" aparece ao lado, dizendo quem sai', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush({
      ...sala, naSala: [{ ...sala.naSala[0], encerraAntes: 'Caio L.' }]
    });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const botoes = [...el.querySelectorAll('button')].map(b => b.textContent?.trim());
    expect(botoes).toContain('Chamar');
    const botao = [...el.querySelectorAll('button')].find(b => b.textContent?.trim() === 'Encerrar e chamar')!;
    expect(el.querySelector('#' + botao.getAttribute('aria-describedby'))?.textContent).toContain('encerra Caio L.');
    botao.click();
    const req = http.expectOne(`${API}/consultas/2/encerrar-e-chamar`);
    expect(req.request.method).toBe('POST');
    req.flush({ id: 2, estado: 'em_atendimento' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });

  it('atendimento esquecido de outro dia aparece com Encerrar, e some sem ele', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush({
      ...sala, esquecidos: [{ consultaId: 9, data: '2026-12-17', inicio: '16:00', profissional: 'Dra. Ana', paciente: 'Lia Souza',
        estado: 'em_atendimento', podeFinalizar: true }]
    });
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const faixa = el.querySelector('.faixa-atencao')!;
    expect(faixa.textContent).toContain('1 atendimento de dia anterior sem encerrar');
    expect(faixa.querySelector('h2')!.textContent).toContain('de 17/12 · não entra nas colunas de hoje');
    expect(faixa.textContent).toContain('Lia Souza');
    expect(faixa.textContent).toContain('17/12/2026 às 16:00');
    (faixa.querySelector('li button') as HTMLButtonElement).click();
    http.expectOne(`${API}/consultas/9/finalizar`).flush({ id: 9, estado: 'atendida' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.faixa-atencao')).toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  async function com(dados: SalaDeEspera) {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(dados);
    await f.whenStable(); f.detectChanges();
    return f;
  }

  it('chegou cedo não é espera; depois do horário conta do horário e avisa quando passa de 30 min', async () => {
    const f = await com({
      ...sala, naSala: [
        { ...sala.naSala[0], consultaId: 2, esperaMinutos: 40, faltamMinutos: 35, alemDoHorarioMinutos: null },
        { ...sala.naSala[0], consultaId: 4, paciente: 'Bia Antes', esperaMinutos: 50, faltamMinutos: null, alemDoHorarioMinutos: 31 },
        { ...sala.naSala[0], consultaId: 5, paciente: 'Caio Hora', esperaMinutos: 3, faltamMinutos: null, alemDoHorarioMinutos: 0 },
        { ...sala.naSala[0], consultaId: 6, paciente: 'Duda Tarde', inicio: '08:30', chegouEm: '08:50', esperaMinutos: 22, faltamMinutos: null,
          alemDoHorarioMinutos: 22, chegouAtrasadoMinutos: 20 },
        { ...sala.naSala[0], consultaId: 7, paciente: 'Eli Agora', inicio: '08:30', chegouEm: '09:40', esperaMinutos: 0, faltamMinutos: null,
          alemDoHorarioMinutos: 0, chegouAtrasadoMinutos: 70 }
      ]
    });
    const el: HTMLElement = f.nativeElement;
    const esperas = [...el.querySelectorAll('#col-naSala .espera')];
    expect(esperas[0].textContent).toContain('Chegou cedo · horário em 35 min');
    expect(esperas[0].classList).not.toContain('longa');
    expect(esperas[1].textContent).toContain('31 min após o horário');
    expect(esperas[1].classList).toContain('longa');
    expect(esperas[2].textContent).toContain('No horário');
    // chegou depois do horário: a espera é desde a chegada
    expect(esperas[3].textContent).toContain('Atrasou 20 min · espera 22 min');
    expect(esperas[4].textContent).toContain('Chegou 1 h 10 atrasado');
    expect(esperas[4].textContent).not.toContain('No horário');
    expect(el.textContent).not.toContain('Esperando há 40 min');
    f.componentInstance.ngOnDestroy();
  });

  it('em atendimento mostra há quanto tempo', async () => {
    const f = await com({ ...sala, emAtendimento: [{ ...sala.emAtendimento[0], emAtendimentoMinutos: 75 }] });
    expect((f.nativeElement as HTMLElement).querySelector('#col-emAtendimento .tempo')!.textContent).toMatch(/Há 1 h 15\s*chamado 09:05/);
    f.componentInstance.ngOnDestroy();
  });

  it('Chamar fica no canto do cartão com ou sem "Encerrar e chamar"; Desfazer chegada é discreto', async () => {
    const f = await com({
      ...sala, naSala: [sala.naSala[0], { ...sala.naSala[0], consultaId: 4, paciente: 'Bia', encerraAntes: 'Caio L.' }]
    });
    const cartoes = [...(f.nativeElement as HTMLElement).querySelectorAll('#col-naSala .fila > li')];
    for (const li of cartoes) expect(li.querySelector('.principal button')!.textContent!.trim()).toBe('Chamar');
    expect(cartoes[1].querySelector('.rapidas')!.textContent).toContain('Encerrar e chamar');
    const desfazer = cartoes[0].querySelector('.rapidas button')!;
    expect(desfazer.textContent!.trim()).toBe('Desfazer chegada');
    expect(desfazer.classList).toContain('btn-texto');
    f.componentInstance.ngOnDestroy();
  });

  it('Faltou pede confirmação, Escape volta, e confirmado marca a falta', async () => {
    const f = await com({ ...sala, aChegar: [{ ...base, podeMarcarFalta: true }] });
    const el: HTMLElement = f.nativeElement;
    const faltou = () => [...el.querySelectorAll('button')].find(b => b.textContent?.trim() === 'Faltou')!;
    faltou().click(); f.detectChanges();
    el.querySelector('.confirmar-falta')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    f.detectChanges();
    expect(el.querySelector('.confirmar-falta')).toBeNull();
    faltou().click(); f.detectChanges();
    expect(el.querySelector('.confirmar-falta')!.textContent).toContain('Não dá para desfazer');
    (el.querySelector('#falta-sim-1') as HTMLButtonElement).click();
    const req = http.expectOne(`${API}/consultas/1/estado`);
    expect(req.request.body).toEqual(jasmine.objectContaining({ estado: 'faltou' }));
    req.flush({ id: 1, estado: 'faltou' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });

  it('ficha e WhatsApp só quando o servidor manda', async () => {
    const f = await com({ ...sala, aChegar: [{ ...base, podeVerFicha: true, conversaId: 77 }, { ...base, consultaId: 8, pacienteId: 8 }] });
    const cartoes = [...(f.nativeElement as HTMLElement).querySelectorAll('#col-aChegar .fila > li')];
    const links = [...cartoes[0].querySelectorAll('a')].map(a => a.getAttribute('href'));
    expect(links).toEqual(['/conversas?id=77']);
    expect(cartoes[1].querySelector('.rapidas')).toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  it('Ficha abre a ficha rápida sobre a sala, sem sair da tela; Escape fecha', async () => {
    const f = await com({ ...sala, aChegar: [{ ...base, podeVerFicha: true }] });
    const el = f.nativeElement as HTMLElement;
    const botao = [...el.querySelectorAll('#col-aChegar .rapidas button')].find(b => b.textContent?.trim() === 'Ficha') as HTMLButtonElement;
    botao.click(); f.detectChanges(); await f.whenStable();
    http.expectOne(`${API}/pacientes/1`).flush({
      paciente: { id: 1, nome: 'Ana Lima', telefone: '84999990000', observacao: 'Prefere manhã', ativo: true },
      consultas: [{ id: 5, inicio: '2020-01-10T09:00', profissionalNome: 'Dra. Carla', estado: 'faltou', encaixe: false },
                  { id: 6, inicio: '2020-02-10T09:00', profissionalNome: 'Dra. Carla', estado: 'atendida', encaixe: false }],
      conversas: null });
    f.detectChanges();
    const ficha = el.querySelector('app-ficha-rapida .ficha-rapida') as HTMLElement;
    expect(ficha.textContent).toContain('Ana Lima');
    expect(ficha.textContent).toContain('1 falta nas últimas 2 consultas.');
    expect(ficha.textContent).toContain('Prefere manhã');
    expect(ficha.querySelector('a.telefone')?.getAttribute('href')).toBe('tel:+5584999990000');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })); f.detectChanges();
    expect(el.querySelector('app-ficha-rapida')).toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  const tecla = (key: string, alvo: EventTarget = document) => alvo.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
  /** A tela no documento (o foco só pega ali) e, se `estreita`, com uma coluna por vez, como abaixo de 861px. */
  async function naPagina(dados: SalaDeEspera, estreita = false) {
    const f = await com(dados);
    const el = f.nativeElement as HTMLElement;
    const estilo = document.createElement('style');
    estilo.textContent = `.coluna:not(.ativa) { display: ${estreita ? 'none' : 'block'} !important; }`;
    el.append(estilo);
    document.body.appendChild(el);
    return { f, el, cartao: el.querySelector<HTMLElement>('#col-aChegar li.cartao-sala')!, fim: () => { el.remove(); f.componentInstance.ngOnDestroy(); } };
  }

  for (const estreita of [false, true])
    it(`C leva o foco ao primeiro a chegar e, no cartão com foco, registra a chegada (${estreita ? 'uma coluna por vez' : 'três colunas'})`, async () => {
      const { el, cartao, fim } = await naPagina(sala, estreita);
      // Abre em "Na sala" (tem gente lá): na janela estreita a coluna A chegar começa escondida.
      expect(cartao.offsetParent === null).toBe(estreita);
      tecla('c');
      expect(document.activeElement).toBe(cartao);
      expect(cartao.offsetParent).not.toBeNull();
      http.expectNone(`${API}/consultas/1/check-in`);
      tecla('c', cartao);
      http.expectOne(`${API}/consultas/1/check-in`).flush({ id: 1, estado: 'aguardando' });
      http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
      expect(TestBed.inject(ToastServico).toasts().some(t => t.texto === 'Joana Prado chegou.')).toBeTrue();
      expect(el.querySelector('#aba-aChegar')!.getAttribute('aria-selected')).toBe(String(estreita));
      fim();
    });

  it('C não age com a pessoa digitando, com janela aberta nem com uma pergunta aberta no cartão', async () => {
    const { f, el, cartao, fim } = await naPagina(sala);
    cartao.focus();
    const campo = document.createElement('input'); el.append(campo);
    tecla('c', campo);
    for (const papel of ['dialog', 'alertdialog']) {
      const janela = document.createElement('div'); janela.setAttribute('role', papel); el.append(janela);
      tecla('c', cartao); janela.remove();
    }
    f.componentInstance.pedirFalta(sala.aChegar[0]); f.detectChanges();
    tecla('c', cartao.querySelector('.confirmar button')!);
    http.expectNone(`${API}/consultas/1/check-in`);
    expect(f.componentInstance.confirmandoFalta()).toBe(1);
    fim();
  });

  it('C e H no cartão em que a ação não vale dizem por quê', async () => {
    const { el, cartao, fim } = await naPagina({ ...sala, aChegar: [{ ...base, podeCheckIn: false }],
      naSala: [{ ...sala.naSala[0], podeChamar: false, chamadaTravada: true, encerraAntes: 'Caio Lima' }] });
    cartao.focus(); tecla('c', cartao);
    const naSala = el.querySelector<HTMLElement>('#col-naSala li.cartao-sala')!;
    naSala.focus(); tecla('h', naSala);
    expect(TestBed.inject(ToastServico).toasts().map(t => t.texto))
      .toEqual(['A chegada deste paciente não pode ser registrada por aqui.', 'Encerre Caio Lima antes de chamar.']);
    fim();
  });

  it('C sem ninguém a chegar avisa em vez de ficar mudo', async () => {
    const { fim } = await naPagina({ ...sala, aChegar: [] });
    tecla('c');
    expect(TestBed.inject(ToastServico).toasts().some(t => t.texto === 'Ninguém a chegar agora.')).toBeTrue();
    fim();
  });

  it('coluna vazia encolhe para dar espaço às outras', async () => {
    const f = await com({ ...sala, aChegar: [] });
    const grade = ((f.nativeElement as HTMLElement).querySelector('.colunas') as HTMLElement).style.getPropertyValue('--grade-colunas');
    expect(grade).toBe('minmax(190px, .55fr) minmax(0, 1fr) minmax(0, 1fr)');
    f.componentInstance.ngOnDestroy();
  });

  const esquecido = (id: number, data = '2026-12-17') => ({ consultaId: id, data, inicio: '16:00', profissional: 'Dra. Ana',
    paciente: 'P' + id, estado: 'em_atendimento', podeFinalizar: true });

  it('leitura antiga que volta depois da nova não recoloca esquecido já encerrado', async () => {
    const f = await com({ ...sala, esquecidos: [esquecido(9), esquecido(10)] });
    f.componentInstance.carregar();
    f.componentInstance.carregar();
    const [velha, nova] = http.match(r => r.url === `${API}/sala-de-espera`);
    nova.flush({ ...sala, esquecidos: [esquecido(10)] });
    velha.flush({ ...sala, esquecidos: [esquecido(9), esquecido(10)] });
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelector('#tit-esquecidos')!.textContent).toContain('1 atendimento de dia anterior');
    f.componentInstance.ngOnDestroy();
  });

  it('trocar o profissional descarta a leitura do filtro anterior, mesmo que volte antes', async () => {
    const f = await com(sala);
    f.componentInstance.carregar();
    f.componentInstance.filtrar(1);
    const [antes, depois] = http.match(r => r.url === `${API}/sala-de-espera`);
    antes.flush({ ...sala, esquecidos: [esquecido(9)] });
    expect(f.componentInstance.sala()!.esquecidos).toBeUndefined();
    depois.flush({ ...sala, esquecidos: [esquecido(10)] });
    expect(f.componentInstance.sala()!.esquecidos![0].consultaId).toBe(10);
    f.componentInstance.ngOnDestroy();
  });

  it('o número da faixa é o total, mesmo com a lista cortada; e diz de que dias são', async () => {
    const f = await com({ ...sala, totalEsquecidos: 24, esquecidos: [esquecido(9), esquecido(10)] });
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('#tit-esquecidos')!.textContent).toContain('24 atendimentos de dias anteriores');
    expect(el.querySelector('.esquecidos details')!.textContent).toContain('Mostrando os 2 mais recentes');
    const p = f.componentInstance;
    expect(p.diasEsquecidos(p.sala()!)).toBe('');
    expect(p.diasEsquecidos({ ...sala, esquecidos: [esquecido(1, '2026-12-17'), esquecido(2, '2026-12-16')] })).toBe('de 16/12 e 17/12');
    expect(p.diasEsquecidos({ ...sala, esquecidos: [esquecido(1), esquecido(2, '2026-12-16'), esquecido(3, '2026-11-30')] })).toBe('de 30/11 a 17/12');
    p.ngOnDestroy();
  });

  it('aviso de esquecidos já visto fica em uma linha, e "Entendi" compacta na hora', async () => {
    const esquecidos = [{ consultaId: 9, data: '2026-12-17', inicio: '16:00', profissional: 'Dra. Ana', paciente: 'Lia Souza',
      estado: 'em_atendimento', podeFinalizar: true }];
    let f = await com({ ...sala, esquecidos });
    let faixa = (f.nativeElement as HTMLElement).querySelector('.faixa-atencao')!;
    expect(faixa.classList).not.toContain('compacta');
    ([...faixa.querySelectorAll('button')].find(b => b.textContent?.trim() === 'Entendi') as HTMLButtonElement).click();
    f.detectChanges();
    expect(faixa.classList).toContain('compacta');
    expect(faixa.querySelector('p')).toBeNull();
    f.componentInstance.ngOnDestroy();

    // Na próxima vez que a tela abre, os mesmos esquecidos já vêm compactos.
    f = await com({ ...sala, esquecidos });
    faixa = (f.nativeElement as HTMLElement).querySelectorAll('.faixa-atencao')[0];
    expect(faixa.classList).toContain('compacta');
    f.componentInstance.ngOnDestroy();
  });

  it('"Encerrar todos" pede confirmação e encerra cada esquecido pela rota de sempre', async () => {
    const esq = (id: number) => ({ consultaId: id, data: '2026-12-17', inicio: '16:00', profissional: 'Dra. Ana', paciente: 'P' + id,
      estado: 'aguardando', podeFinalizar: true });
    const f = await com({ ...sala, esquecidos: [esq(9), esq(10), { ...esq(11), podeFinalizar: false }] });
    const el: HTMLElement = f.nativeElement;
    (el.querySelector('#encerrar-todos') as HTMLButtonElement).click(); f.detectChanges();
    expect(el.querySelector('.esquecidos .confirmar')!.textContent).toContain('Encerrar 2 atendimentos de dias anteriores');
    (el.querySelector('#encerrar-todos-sim') as HTMLButtonElement).click();
    http.expectOne(`${API}/consultas/9/finalizar`).flush({ id: 9, estado: 'atendida' });
    http.expectOne(`${API}/consultas/10/finalizar`).flush({ id: 10, estado: 'atendida' });
    http.expectNone(`${API}/consultas/11/finalizar`);
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });

  it('Encerrar quem está em atendimento pergunta antes, com nome e consequência; Voltar não chama o servidor', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    f.componentInstance.aba.set('emAtendimento'); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    el.querySelector<HTMLButtonElement>('#encerrar-3')!.click(); f.detectChanges();
    expect(el.querySelector('.confirmar')!.textContent).toContain('Encerrar o atendimento de Caio Lima?');
    expect(el.querySelector('.confirmar')!.textContent).toContain('não dá para desfazer');
    el.querySelector<HTMLButtonElement>('#encerrar-voltar-3')!.click(); f.detectChanges();
    expect(el.querySelector('.confirmar')).toBeNull();
    el.querySelector<HTMLButtonElement>('#encerrar-3')!.click(); f.detectChanges();
    [...el.querySelectorAll<HTMLButtonElement>('.confirmar button')].find(b => b.textContent?.trim() === 'Encerrar atendimento')!.click();
    http.expectOne(`${API}/consultas/3/finalizar`).flush({ id: 3, estado: 'atendida' });
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    f.componentInstance.ngOnDestroy();
  });

  it('falha ao reler com a sala na tela: avisa que a lista é antiga, sem apagar', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(sala);
    await f.whenStable(); f.detectChanges();
    f.componentInstance.carregar();
    http.expectOne(r => r.url === `${API}/sala-de-espera`).flush(null, { status: 500, statusText: 'x' });
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.erro-carga')!.textContent).toContain('não atualizou');
    expect(el.textContent).toContain('Joana Prado');
    f.componentInstance.ngOnDestroy();
  });
});
