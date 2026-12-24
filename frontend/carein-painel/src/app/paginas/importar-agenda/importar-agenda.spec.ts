import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ImportarAgenda } from './importar-agenda';
import { ConferenciaDeAgenda, ConsultaConferida, ImportacaoDeAgendaFeita, LinhaAgenda, TelaDeAgenda } from '../../nucleo/modelos';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { API } from '../../nucleo/api-base';

/** Importar a agenda: erro e conflito seguram, o nome trocado se resolve de uma vez e os lembretes esperam o dono. */
describe('Importar a agenda', () => {
  let http: HttpTestingController;
  const B = `${API}/agenda-importada`;
  const feita = (i: Partial<ImportacaoDeAgendaFeita> = {}): ImportacaoDeAgendaFeita => ({
    id: 7, situacao: 'aguardando', quando: '2026-12-24T15:00', por: 'Dona', fonte: 'agenda.xlsx', consultas: 2, pacientes: 1,
    liberadaEm: null, liberadaPor: null, desfeitaEm: null, desfeitaPor: null, apagadas: null, ...i
  });
  const tela = (t: Partial<TelaDeAgenda> = {}): TelaDeAgenda => ({ dddSugerido: '84', maxConsultas: 1000, profissionais: [{ id: 1, nome: 'Dra. Marina' }], tipos: [], importacoes: [], ...t });
  const linha = (paciente: string, l: Partial<LinhaAgenda> = {}): LinhaAgenda => ({
    paciente, telefone: '98888-7777', data: '15/01/2027', hora: '09:00', profissional: 'Marina', tipo: null, duracao: null,
    pacienteId: null, profissionalId: null, tipoConsultaId: null, aceitar: false, incluir: true, ...l
  });
  const conferida = (l: LinhaAgenda, c: Partial<ConsultaConferida> = {}): ConsultaConferida => ({
    numero: 1, linha: l, situacao: 'nova', telefone: null, inicio: '2027-01-15T09:00', duracaoMinutos: 30, profissional: 'Dra. Marina', tipo: null,
    pacienteNovo: true, parecido: null, erros: {}, avisos: [], conflitos: [], ...c
  });
  const conferencia = (linhas: ConsultaConferida[], c: Partial<ConferenciaDeAgenda> = {}): ConferenciaDeAgenda => {
    const n = (s: string) => linhas.filter(l => l.linha.incluir && l.situacao === s).length;
    return {
      linhas, novas: n('nova'), paraDecidir: n('para_decidir'), jaNaAgenda: n('ja_na_agenda'), repetidas: 0, passadas: 0, comErro: n('com_erro'), pacientesNovos: n('nova'),
      primeiroDia: '2027-01-15', ultimoDia: '2027-01-15', profissionaisSemPar: [], tiposSemPar: [], colunasIgnoradas: [], ...c
    };
  };
  const depois = (ms: number) => new Promise(r => setTimeout(r, ms));

  async function abrir(t = tela()) {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(ImportarAgenda);
    const pronto = async () => { await f.whenStable(); f.detectChanges(); };
    f.detectChanges(); http.expectOne(B).flush(t); await pronto();
    const el = f.nativeElement as HTMLElement;
    const botao = (texto: string) => [...el.querySelectorAll('button')].find(b => b.textContent!.trim().startsWith(texto))!;
    const conferir = async (r: ConferenciaDeAgenda) => {
      await depois(500);
      const q = http.expectOne(`${B}/conferir`);
      q.flush(r); await pronto();
      return q.request.body;
    };
    const ler = async (r: ConferenciaDeAgenda) => { f.componentInstance.ler('x'); http.expectOne(`${B}/ler`).flush(r); await pronto(); };
    return { f, c: f.componentInstance, el, pronto, botao, conferir, ler };
  }
  afterEach(() => http?.verify());

  it('conflito segura a importação até decidir; aceito, vira encaixe e pede regra e confirmação', async () => {
    const { c, el, pronto, botao, conferir, ler } = await abrir();
    const ana = linha('Ana'), beto = linha('Beto');
    const conflito = { situacao: 'para_decidir' as const, conflitos: ['No mesmo horário de Ana, na linha 1 (09:00 às 09:30).'] };
    await ler(conferencia([conferida(ana), conferida(beto, conflito)]));
    await conferir(conferencia([conferida(ana), conferida(beto, conflito)]));
    expect(el.textContent).toContain('No mesmo horário de Ana');
    expect(botao('Importar').disabled).toBeTrue();
    expect(c.impedimento()).toContain('decida 1 conflito');
    c.importar();   // travado: não sai pedido nenhum

    botao('Marcar assim mesmo').click(); await pronto();
    const corpo = await conferir(conferencia([conferida(ana), conferida({ ...beto, aceitar: true }, { conflitos: conflito.conflitos })]));
    expect(corpo.linhas.map((l: LinhaAgenda) => l.aceitar)).toEqual([false, true]);
    expect(el.textContent).toContain('Entra como encaixe');
    expect(c.impedimento()).toContain('pacientes novos');
    c.regra.set('ninguem');
    expect(c.impedimento()).toContain('confirmação');
    c.confirmo.set(true); await pronto();

    botao('Importar 2 consultas').click();
    const r = http.expectOne(`${B}/importar`);
    expect(r.request.body.regra).toBe('ninguem');
    r.flush({ importacaoId: 7, consultas: 2, pacientes: 2, jaNaAgenda: 0, passadas: 0 });
    http.expectOne(B).flush(tela({ importacoes: [feita()] })); await pronto();
    http.expectOne(`${B}/importacoes/7`).flush({ id: 7, liberada: false, consultas: 0, comLembrete: 0, aviso: null, dias: [] }); await pronto();
    expect(c.temAlteracoes()).toBeFalse();
    expect(document.activeElement?.id ?? '').toBe(el.isConnected ? 'ca-7' : '');
  });

  it('escolher quem é o nome da planilha vale para todas as linhas dele e continua podendo trocar', async () => {
    const { c, el, conferir, ler } = await abrir();
    const a = linha('Ana', { profissional: 'Dr. Zeca' }), b = linha('Beto', { profissional: 'dr. zeca' }), x = linha('Caio');
    const erro = { situacao: 'com_erro' as const, erros: { profissional: 'não está em quem atende' }, profissional: null };
    const r = conferencia([conferida(a, erro), conferida(b, erro), conferida(x)], { profissionaisSemPar: [{ texto: 'Dr. Zeca', linhas: 2 }] });
    await ler(r); await conferir(r);
    expect(el.textContent).toContain('em 2 consultas');
    c.escolherPar('profissional', 'Dr. Zeca', 1);
    const corpo = await conferir(conferencia([a, b, x].map(l => conferida(l))));
    expect(corpo.linhas.map((l: LinhaAgenda) => l.profissionalId)).toEqual([1, 1, null]);
    expect(c.profissionais()).toEqual([{ texto: 'Dr. Zeca', linhas: 2, id: 1 }]);
  });

  it('os lembretes só saem depois de marcar que conferiu', async () => {
    const { el, pronto, botao } = await abrir(tela({ importacoes: [feita()] }));
    http.expectOne(`${B}/importacoes/7`).flush({
      id: 7, liberada: false, consultas: 2, comLembrete: 1, aviso: null,
      dias: [{ data: '2027-01-15', consultas: [{ id: 1, hora: '09:00', paciente: 'Ana', profissional: 'Dra. Marina', tipo: null, encaixe: false, semLembretePorque: null }] }]
    }); await pronto();
    expect(el.textContent).toContain('Lembretes parados');
    expect(botao('Liberar os lembretes').disabled).toBeTrue();
    (el.querySelector('app-conferir-agenda input[type=checkbox]') as HTMLInputElement).click(); await pronto();
    botao('Liberar os lembretes').click();
    http.expectOne(`${B}/importacoes/7/liberar`).flush({ consultas: 2, lembretes: 2 });
    http.expectOne(B).flush(tela({ importacoes: [feita({ situacao: 'liberada', liberadaEm: '2026-12-24T15:10', liberadaPor: 'Dona' })] })); await pronto();
    expect(el.querySelector('app-conferir-agenda')).toBeNull();
    expect(el.textContent).toContain('Conferida');
  });

  it('desfazer diz antes quantas saem e quantas ficam', async () => {
    const { c, pronto } = await abrir(tela({ importacoes: [feita({ situacao: 'liberada', liberadaEm: '2026-12-24T15:10', liberadaPor: 'Dona' })] }));
    const pergunta = spyOn(TestBed.inject(DialogoServico), 'confirmar').and.resolveTo(false);
    c.desfazer(c.tela()!.importacoes[0]);
    http.expectOne(`${B}/importacoes/7/desfazer`).flush({ apagar: 1, manter: 1, pacientesQueSaem: 1, motivos: ['1 já aconteceu'] }); await pronto();
    expect(pergunta.calls.mostRecent().args[0].texto).toBe('1 consulta sai da agenda. 1 paciente que só existia por causa da importação também sai. 1 fica: 1 já aconteceu. Nenhum paciente é avisado.');
    expect(c.desfazendo()).toBeNull();   // disse não: nada foi pedido
  });
});
