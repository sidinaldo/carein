import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ImplantacaoPagina } from './implantacao';
import { ConferenciaQuemAtende, GuiaDaImplantacao, LinhaQuemAtende, PassoOnboarding, SemanaSugerida } from '../../nucleo/modelos';
import { ImplantacaoServico } from '../../nucleo/servicos/implantacao.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { API } from '../../nucleo/api-base';
import { erroDaSemana, semanaDe, semanaEmTexto, turnosDa } from './editor-semana';

/** A implantação guiada: abre no que falta, mostra o que o servidor conferiu e não promete o que não sai. */
describe('Implantação guiada', () => {
  let http: HttpTestingController;
  const B = `${API}/implantacao`;
  const passo = (codigo: string, nome: string, feito: boolean, opcional = false): PassoOnboarding => ({ codigo, nome, titulo: nome, feito, opcional });
  const guia = (feitos: string[], extra: Partial<GuiaDaImplantacao> = {}): GuiaDaImplantacao => ({
    passos: [passo('tipo_consulta', 'Tipo de clínica', true), passo('dados_clinica', 'Telefone da clínica', true),
      passo('profissional', 'Quem atende', feitos.includes('profissional')), passo('grade', 'Horários', feitos.includes('grade')),
      passo('whatsapp', 'WhatsApp', feitos.includes('whatsapp')), passo('equipe', 'Recepção', false, true), passo('consulta_teste', 'Consulta de teste', false)],
    concluido: false, telefone: '(84) 3222-1100', limite: { plano: 'Consultório', limite: 3, ativos: 1 }, profissionais: [],
    whatsapp: { conectado: false, numero: null, lembretes: { codigo: 'nao_envia', tom: 'perigo', texto: 'Ligados, mas não enviando: nenhum número conectado', curto: '', causa: '', acao: null, rota: null } },
    teste: null, ...extra
  });
  const ana = { id: 7, nome: 'Dra. Ana', temHorario: false }, beto = { id: 8, nome: 'Dr. Beto', temHorario: true };
  const sugerida: SemanaSugerida = {
    turnos: [1, 2, 3, 4, 5].flatMap(d => [{ diaSemana: d, inicio: '08:00', fim: '12:00' }, { diaSemana: d, inicio: '14:00', fim: '18:00' }]),
    sabado: [{ diaSemana: 6, inicio: '08:00', fim: '12:00' }], feriados: [], temNacionais: false,
    profissionais: [{ id: 7, nome: 'Dra. Ana', turnos: [] }, { id: 8, nome: 'Dr. Beto', turnos: [{ diaSemana: 2, inicio: '08:00', fim: '12:00' }] }]
  };
  const linha = (nome: string, l: Partial<LinhaQuemAtende> = {}): LinhaQuemAtende => ({ nome, especialidades: '', registro: null, duracao: '30', email: null, acesso: 'sem', papel: 'medico', ...l });
  const conferencia = (c: Partial<ConferenciaQuemAtende>): ConferenciaQuemAtende => ({ linhas: [], novos: 0, jaCadastrados: 0, comErro: 0, limite: { plano: null, limite: 3, ativos: 1 }, impedimento: null, especialidadesNovas: [], colunasIgnoradas: [], ...c });

  async function abrir(g: GuiaDaImplantacao) {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthServico).usuario.set({ id: 1, permissoes: ['configurar_clinica'] } as never);
    const f = TestBed.createComponent(ImplantacaoPagina);
    const pronto = async () => { await f.whenStable(); f.detectChanges(); };
    f.detectChanges(); http.expectOne(`${B}/guia`).flush(g); await pronto();
    const el = f.nativeElement as HTMLElement;
    const botao = (t: string) => [...el.querySelectorAll('button')].find(b => b.textContent!.trim().startsWith(t))!;
    const clicar = async (t: string) => { botao(t).click(); await pronto(); };
    return { f, el, pronto, botao, clicar };
  }
  const depois = (ms: number) => new Promise(r => setTimeout(r, ms));
  afterEach(() => http?.verify());

  it('o tipo de clínica diz qual é, ou que ainda não foi escolhido', async () => {
    const { el } = await abrir(guia([]));
    expect(el.textContent).toContain('tipo ainda não escolhido');
    TestBed.resetTestingModule();
    const { el: comTipo } = await abrir(guia([], { tipoNome: 'Odontologia' }));
    expect(comTipo.textContent).toContain('Odontologia');
  });

  it('abre no primeiro passo que falta, conta só os obrigatórios e diz o limite do plano sem falar em valor', async () => {
    const { el } = await abrir(guia([]));
    expect(el.querySelector('.andamento')!.textContent).toContain('2 de 6 passos');
    expect(el.querySelector('#passo-profissional')!.getAttribute('aria-expanded')).toBe('true');
    expect(el.querySelector('app-quem-atende')!.textContent).toContain('cabem mais 2');
    expect(el.textContent).not.toContain('R$');
  });

  it('lista colada: erro no campo certo, botão travado com o motivo; corrigida, grava e mostra o convite', async () => {
    const { f, el, pronto, botao, clicar } = await abrir(guia([]));
    await clicar('Colar uma lista');
    const t = el.querySelector<HTMLTextAreaElement>('#qa-texto')!;
    t.value = 'Dra. Ana;;;33'; t.dispatchEvent(new Event('input')); await pronto();
    await clicar('Conferir a lista');
    const errada = linha('Dra. Ana', { duracao: '33', email: 'ana@x.com', acesso: 'convite' });
    const r1 = conferencia({ linhas: [{ numero: 1, linha: errada, situacao: 'com_erro', erros: { duracao: 'De 5 a 480 minutos, de 5 em 5.' }, avisos: [] }], comErro: 1, colunasIgnoradas: ['Sala'] });
    http.expectOne(`${B}/quem-atende/ler`).flush(r1); await pronto();
    expect(f.componentInstance.temAlteracoes()).toBeTrue();
    await depois(500); http.expectOne(`${B}/quem-atende/conferir`).flush(r1); await pronto();
    const dur = el.querySelector<HTMLInputElement>('[id^=qa-dur-]')!;
    expect(dur.getAttribute('aria-invalid')).toBe('true');
    expect(el.querySelector('#' + dur.getAttribute('aria-describedby'))!.textContent).toContain('de 5 em 5');
    expect(botao('Cadastrar').disabled).toBeTrue();
    expect(el.querySelector('.motivo-desabilitado')!.textContent).toContain('corrija 1 linha');

    dur.value = '30'; dur.dispatchEvent(new Event('input')); await pronto();
    // Entre a mudança e a resposta, a conferência antiga não libera nada.
    expect(botao('Cadastrar').disabled).toBeTrue();
    await depois(500);
    const c = http.expectOne(`${B}/quem-atende/conferir`);
    expect(c.request.body.linhas[0]).toEqual({ ...errada, duracao: '30' });
    c.flush(conferencia({ linhas: [{ numero: 1, linha: { ...errada, duracao: '30' }, situacao: 'novo', erros: {}, avisos: [] }], novos: 1 })); await pronto();
    await clicar('Cadastrar 1 pessoa');
    http.expectOne(r => r.method === 'POST' && r.url === `${B}/quem-atende`).flush({ criados: 1, jaCadastrados: 0, especialidadesCriadas: [],
      convites: [{ usuarioId: 3, nome: 'Dra. Ana', email: 'ana@x.com', token: 'tok-1', expiraEm: '2026-12-31T12:00:00Z' }] });
    http.expectOne(`${B}/guia`).flush(guia(['profissional'], { profissionais: [ana] })); await pronto();
    // Segue sozinho para os horários, e o link continua no passo anterior.
    http.expectOne(`${B}/semana`).flush(sugerida); await pronto();
    expect(el.querySelector('#passo-grade')!.getAttribute('aria-expanded')).toBe('true');
    expect(el.querySelector<HTMLInputElement>('.convites input')!.value).toContain('/convite#tok-1');
  });

  it('semana: marca só quem não tem horário, aceita exceção e feriado da cidade, e não apaga quem já tem', async () => {
    const { f, el, pronto, botao, clicar } = await abrir(guia(['profissional'], { profissionais: [ana, beto] }));
    http.expectOne(`${B}/semana`).flush(sugerida); await pronto();
    expect(f.componentInstance.temAlteracoes()).toBeFalse();   // sugestão intocada não prende ninguém
    expect(el.querySelector<HTMLInputElement>('#seg-7')!.checked).toBeTrue();
    expect(el.querySelector<HTMLInputElement>('#seg-8')!.checked).toBeFalse();
    expect(el.querySelector('.quem')!.textContent).toContain('Fica como está: ter, 08:00 às 12:00');
    await clicar('Outro horário');
    el.querySelectorAll<HTMLInputElement>('.propria .turno input[type=checkbox]')[0].click(); await pronto();
    await clicar('Adicionar feriado da cidade');
    expect(botao('Aplicar a semana').disabled).toBeTrue();
    const data = el.querySelector<HTMLInputElement>('[id^=fer-data-]')!, nome = el.querySelector<HTMLInputElement>('[id^=fer-nome-]')!;
    data.value = '3102'; data.dispatchEvent(new Event('input')); data.dispatchEvent(new Event('blur')); await pronto();
    expect(el.querySelector('[id^=fer-ed-]')!.textContent).toContain('21/11');
    data.value = '2111'; data.dispatchEvent(new Event('input')); nome.value = 'Padroeira'; nome.dispatchEvent(new Event('input')); await pronto();
    await clicar('Aplicar a semana');
    const p = http.expectOne(r => r.method === 'PUT');
    expect(p.request.body).toEqual({ turnos: sugerida.turnos, feriadosNacionais: true, feriadosMunicipais: [{ dia: 21, mes: 11, nome: 'Padroeira' }],
      profissionais: [{ profissionalId: 7, turnos: [1, 2, 3, 4, 5].map(d => ({ diaSemana: d, inicio: '14:00', fim: '18:00' })) }] });
    p.flush({ profissionais: 1, feriadosCriados: 12, consultasAfetadas: [] });
    http.expectOne(`${B}/semana`).flush({ ...sugerida, temNacionais: true });
    http.expectOne(`${B}/guia`).flush(guia(['profissional', 'grade'], { profissionais: [ana, beto] })); await pronto();
    expect(el.querySelector('#passo-whatsapp')!.getAttribute('aria-expanded')).toBe('true');
  });

  it('consulta de teste: sem número conectado não oferece o lembrete; apagar pergunta antes', async () => {
    const g = guia(['profissional', 'grade', 'whatsapp'], { profissionais: [beto] });
    const { el, pronto, clicar } = await abrir(g);
    const enviar = el.querySelector<HTMLInputElement>('#tst-enviar')!;
    expect(enviar.disabled).toBeTrue(); expect(enviar.checked).toBeFalse();
    const fone = el.querySelector<HTMLInputElement>('#tst-fone')!;
    fone.value = '84999112233'; fone.dispatchEvent(new Event('input')); await pronto();
    await clicar('Marcar consulta de teste');
    const m = http.expectOne(`${B}/teste`);
    expect(m.request.body).toEqual({ telefone: '(84) 99911-2233', profissionalId: null, enviarLembrete: false });
    const teste = { consultaId: 1, inicio: '2099-12-28T08:00', profissionalNome: 'Dr. Beto', telefone: '(84) 99911-2233', estado: 'agendada',
      lembrete: { tipo: 'd1' as const, agendadoPara: '2099-12-27T08:00', estado: 'pendente' as const, motivo: null, tentativas: 0 } };
    m.flush(teste); http.expectOne(`${B}/guia`).flush({ ...g, teste }); await pronto();
    expect(el.querySelector('app-consulta-teste')!.textContent).toContain('Vai sair em');
    const pergunta = spyOn(TestBed.inject(DialogoServico), 'confirmar').and.resolveTo(false);
    await clicar('Apagar o teste'); http.expectNone(r => r.method === 'DELETE');
    pergunta.and.resolveTo(true);
    await clicar('Apagar o teste'); http.expectOne(r => r.method === 'DELETE').flush(null);
    http.expectOne(`${B}/guia`).flush(g); await pronto();
  });

  it('consulta de teste: sair para ligar os lembretes e voltar mantém o que foi digitado', async () => {
    const g = guia(['profissional', 'grade', 'whatsapp'], { profissionais: [beto], whatsapp: { conectado: true, numero: 'Recepção',
      lembretes: { codigo: 'desligado', tom: 'atencao', texto: 'Lembretes desligados', curto: '', causa: '', acao: 'Ligar os lembretes', rota: '/clinica?aba=lembretes' } } });
    const { f, el, pronto } = await abrir(g);
    const ligar = [...el.querySelectorAll('app-consulta-teste a')].find(x => x.textContent!.includes('Ligar os lembretes'))!;
    expect(ligar.getAttribute('href')).toBe('/clinica?aba=lembretes&de=implantacao');
    const fone = el.querySelector<HTMLInputElement>('#tst-fone')!;
    fone.value = '84999112233'; fone.dispatchEvent(new Event('input')); await pronto();
    f.destroy();
    const volta = TestBed.createComponent(ImplantacaoPagina);
    volta.detectChanges(); http.expectOne(`${B}/guia`).flush(g); await volta.whenStable(); volta.detectChanges(); await volta.whenStable();
    expect((volta.nativeElement as HTMLElement).querySelector<HTMLInputElement>('#tst-fone')!.value).toBe('(84) 99911-2233');
    expect(TestBed.inject(ImplantacaoServico).rascunhoDoTeste(99)).toBeNull();
  });

  it('a semana simples vai e volta, e aponta o turno impossível', () => {
    http = undefined as never;
    const s = semanaDe(sugerida.turnos, sugerida.sabado);
    expect(turnosDa(s)).toEqual(sugerida.turnos);
    expect(semanaEmTexto([...sugerida.turnos, ...sugerida.sabado])).toBe('seg a sex, 08:00 às 12:00 e 14:00 às 18:00; sáb, 08:00 às 12:00');
    expect(erroDaSemana(s)).toBe('');
    expect(erroDaSemana({ ...s, tarde: { ligado: true, inicio: '11:00', fim: '18:00' } })).toContain('antes de a manhã');
    expect(erroDaSemana({ ...s, dias: s.dias.map(() => false) })).toContain('ao menos um dia');
  });
});
