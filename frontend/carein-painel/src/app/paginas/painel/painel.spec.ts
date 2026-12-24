import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Painel } from './painel';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { FilaDoDia, MetricasPainel } from '../../nucleo/modelos';
import { ConexaoServico } from '../../nucleo/servicos/conexao.servico';
import { API } from '../../nucleo/api-base';

/** O painel: quem precisa da recepção primeiro; a situação e as métricas vêm do servidor. */
describe('Painel da recepção', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http?.verify(); http = undefined as never; });

  const fila: FilaDoDia = {
    data: '2026-12-18',
    resumo: [{ situacao: 'nao_respondeu', quantidade: 1 }, { situacao: 'confirmou', quantidade: 1 }],
    itens: [
      { consultaId: 1, inicio: '2026-12-18T08:00', fim: '2026-12-18T08:30', profissionalId: 1, profissional: 'Dra. Ana', pacienteId: 1,
        paciente: 'Joana Prado', telefone: '(84) 99701-2233', estado: 'confirmada', situacao: 'confirmou', detalhe: 'pelo WhatsApp, 17/12 às 09:00', precisaAgir: false },
      { consultaId: 2, inicio: '2026-12-18T09:00', fim: '2026-12-18T09:30', profissionalId: 1, profissional: 'Dra. Ana', pacienteId: 2,
        paciente: 'Rita Nunes', telefone: '(84) 99703-6677', estado: 'agendada', situacao: 'nao_respondeu',
        detalhe: 'Lembrete da véspera enviado 17/12 às 09:00, sem resposta.', precisaAgir: true }
    ]
  };
  const metricas: MetricasPainel = {
    de: '2026-11-18', ate: '2026-12-17', consultas: 40, confirmacoes: 30, confirmacoesPeloPaciente: 25, taxaDeConfirmacao: 75,
    cancelamentos: 4, cancelamentosPeloPaciente: 3, remarcacoes: 2, atendidas: 20, faltas: 2, taxaDeFalta: 9,
    vagasAbertas: 4, vagasReaproveitadas: 3, lembretesEnviados: 60, lembretesNaoSairam: 1
  };

  async function abrir(gestos: string[]) {
    TestBed.inject(AuthServico).usuario.set({ id: 1, nome: 'Rita', email: 'r@x', papel: 'recepcionista', permissoes: gestos } as never);
    const f = TestBed.createComponent(Painel);
    f.detectChanges();
    return f;
  }

  it('põe primeiro quem precisa da recepção e mostra as métricas', async () => {
    const f = await abrir(['ver_agenda']);
    http.expectOne(r => r.url === `${API}/painel/fila-do-dia`).flush(fila);
    http.expectOne(r => r.url === `${API}/painel/metricas`).flush(metricas);
    await f.whenStable();
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const agir = el.querySelectorAll('li.agir');
    expect(agir.length).toBe(1);
    expect(agir[0].textContent).toContain('Rita Nunes');
    expect(agir[0].textContent).toContain('Não respondeu');
    expect(el.querySelector('.resumo')?.textContent).toContain('1 Confirmou');
    expect(el.querySelector('.destaque')?.textContent).toContain('3');
    expect(el.querySelector('.numeros')?.textContent).toContain('75%');
  });

  it('consulta que terminou sem registro: Atendida num toque, Faltou pergunta antes; as de outro dia abrem no dia delas', async () => {
    const f = await abrir(['ver_agenda', 'agendar']);
    const el: HTMLElement = f.nativeElement;
    const vencida = (id: number, inicio: string) => ({ ...fila.itens[0], consultaId: id, paciente: `Pac ${id}`, inicio, situacao: 'sem_registro', precisaAgir: true, passou: true, acao: 'registrar' });
    const resposta = { ...fila, itens: [], resumo: [], vencidas: [vencida(71, '2026-12-10T08:30'), vencida(72, '2026-12-09T08:30')], totalVencidas: 5 };
    http.expectOne(r => r.url === `${API}/painel/fila-do-dia`).flush(resposta);
    http.expectOne(r => r.url === `${API}/painel/metricas`).flush(metricas);
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.contagem-acao')!.textContent).toContain('5');
    expect(el.textContent).toContain('Mais 3 consultas de outros dias');
    expect(el.querySelector<HTMLAnchorElement>('li.agir a[href*="consulta=71"]')!.href).toContain('data=2026-12-10');
    const botao = (t: string) => [...el.querySelectorAll<HTMLButtonElement>('li.agir button')].find(b => b.textContent!.trim() === t)!;
    botao('Faltou').click(); f.detectChanges();
    http.expectNone(`${API}/consultas/71/estado`);
    expect(el.textContent).toContain('Não dá para desfazer');
    botao('Marcar falta').click();
    const falta = http.expectOne(`${API}/consultas/71/estado`);
    expect(falta.request.body.estado).toBe('faltou');
    falta.flush({});
    http.expectOne(r => r.url === `${API}/painel/fila-do-dia`).flush({ ...resposta, vencidas: [resposta.vencidas[1]], totalVencidas: 1 });
    await f.whenStable(); f.detectChanges();
    botao('Atendida').click();
    expect(http.expectOne(`${API}/consultas/72/estado`).request.body.estado).toBe('atendida');
  });

  it('o médico abre nas suas e alterna para a clínica; trocar rápido fica com a última resposta', async () => {
    const f = await abrir(['ver_agenda']);
    const el: HTMLElement = f.nativeElement;
    const botao = (t: string) => [...el.querySelectorAll<HTMLButtonElement>('.escopo button')].find(b => b.textContent!.includes(t))!;
    const abriu = http.expectOne(r => r.url === `${API}/painel/fila-do-dia`);
    expect(abriu.request.params.has('escopo')).toBeFalse();
    abriu.flush({ ...fila, itens: [], resumo: [], escopo: 'minhas' });
    http.expectOne(r => r.url === `${API}/painel/metricas`).flush(metricas);
    await f.whenStable(); f.detectChanges();
    expect(el.textContent).toContain('Nenhuma consulta sua hoje');
    expect(botao('Minhas consultas').getAttribute('aria-pressed')).toBe('true');
    botao('Toda a clínica').click();
    const primeira = http.expectOne(r => r.params.get('escopo') === 'clinica');
    f.componentInstance.andar(1);
    http.expectOne(r => r.params.get('escopo') === 'clinica').flush({ ...fila, escopo: 'clinica' });
    primeira.flush({ ...fila, itens: [], escopo: 'clinica' });
    await f.whenStable(); f.detectChanges();
    expect(botao('Toda a clínica').getAttribute('aria-pressed')).toBe('true');
    expect(el.querySelectorAll('li.agir').length).toBe(1);
  });

  it('sem número de WhatsApp conectado, avisa só quem pode conectar', async () => {
    TestBed.inject(ConexaoServico).semNumero.set(true);
    const avisos: boolean[] = [];
    for (const gestos of [['gerenciar_conexoes'], ['gerenciar_cadastros']]) {
      const f = await abrir(gestos);
      await f.whenStable(); f.detectChanges();
      avisos.push(!!(f.nativeElement as HTMLElement).querySelector('.aviso-whatsapp a[href="/conexoes"]'));
    }
    expect(avisos).toEqual([true, false]);
  });

  it('muda o dia da fila pelo servidor', async () => {
    const f = await abrir(['ver_agenda']);
    http.expectOne(r => r.url === `${API}/painel/fila-do-dia`).flush(fila);
    http.expectOne(r => r.url === `${API}/painel/metricas`).flush(metricas);
    f.componentInstance.mudarDia('2026-12-24');
    const r = http.expectOne(x => x.url === `${API}/painel/fila-do-dia`);
    expect(r.request.params.get('data')).toBe('2026-12-24');
    r.flush({ ...fila, itens: [], resumo: [] });
  });

  it('sem ver a agenda, não pede nada ao servidor', async () => {
    const f = await abrir(['gerenciar_cadastros']);
    await f.whenStable();
    expect((f.nativeElement as HTMLElement).querySelector('.metricas')).toBeNull();
  });

  it('sala, atendimento e esquecidos precisam de você; o passado fica recolhido e a lista começa da próxima', async () => {
    const f = await abrir(['ver_agenda']);
    const base = fila.itens[0];
    const hoje = f.componentInstance.hoje();
    http.expectOne(r => r.url === `${API}/painel/fila-do-dia`).flush({
      data: hoje, resumo: [],
      itens: [
        { ...base, consultaId: 1, paciente: 'Passou Cedo', situacao: 'atendida', precisaAgir: false, passou: true },
        { ...base, consultaId: 2, paciente: 'Na Sala', situacao: 'chegou', precisaAgir: true, passou: false },
        { ...base, consultaId: 3, paciente: 'Mais Tarde', situacao: 'confirmou', precisaAgir: false, passou: false }
      ],
      esquecidos: [{ ...base, consultaId: 9, paciente: 'De Ontem', situacao: 'em_atendimento', detalhe: 'De 18/12 às 14:30 e ninguém encerrou.', precisaAgir: true, passou: true }]
    });
    http.expectOne(r => r.url === `${API}/painel/metricas`).flush(metricas);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const agir = [...el.querySelectorAll('li.agir')];
    expect(agir.map(l => l.querySelector('strong')!.textContent)).toEqual(['Na Sala', 'De Ontem']);
    expect(agir[1].textContent).toContain('De outro dia');
    expect(agir[0].querySelector('.acoes-linha a')!.getAttribute('href')).toBe('/sala-de-espera');
    expect(el.textContent).not.toContain('Ninguém precisa de você');
    const secoes = [...el.querySelectorAll('.secao-fila')];
    expect(secoes[1].textContent).toContain('Próximas consultas');
    expect(secoes[1].textContent).toContain('Mais Tarde');
    const passadas = el.querySelector('details.passadas') as HTMLDetailsElement;
    expect(passadas.open).toBeFalse();
    expect(passadas.textContent).toContain('Já passaram');
    expect(passadas.textContent).toContain('Passou Cedo');
  });

  it('cada item de "Precisam de você" tem a ação de um toque que o servidor libera, no mesmo canto', async () => {
    const f = await abrir(['ver_agenda', 'agendar']);
    const base = fila.itens[0];
    const hoje = f.componentInstance.hoje();
    http.expectOne(r => r.url === `${API}/painel/fila-do-dia`).flush({
      data: hoje, resumo: [],
      itens: [
        { ...base, consultaId: 2, paciente: 'Na Sala', situacao: 'chegou', precisaAgir: true, passou: false, acao: 'chamar' },
        { ...base, consultaId: 4, paciente: 'Sem Resposta', situacao: 'nao_respondeu', precisaAgir: true, passou: false, acao: 'confirmar' },
        { ...base, consultaId: 5, paciente: 'Sem Nada', situacao: 'sem_lembrete', precisaAgir: true, passou: false, acao: null }
      ]
    });
    http.expectOne(r => r.url === `${API}/painel/metricas`).flush(metricas);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const linhas = [...el.querySelectorAll('li.agir')];
    expect(linhas.map(l => l.querySelector('.acao-um-toque')!.textContent!.trim())).toEqual(['Chamar', 'Confirmar', '']);
    (linhas[0].querySelector('.acao-um-toque button') as HTMLButtonElement).click();
    http.expectOne(`${API}/consultas/2/chamar`).flush({ id: 2 });
    http.expectOne(r => r.url === `${API}/painel/fila-do-dia`).flush({ data: hoje, resumo: [], itens: [] });
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('li.agir')).toBeNull();
  });
});
