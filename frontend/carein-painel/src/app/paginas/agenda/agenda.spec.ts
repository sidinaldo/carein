import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Agenda, inicioDaSemana, somarDias } from './agenda';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { API } from '../../nucleo/api-base';
import { Consulta } from '../../nucleo/modelos';

/** A agenda desenha o que o servidor manda (consultas e horários livres), pede a marcação e, no 409,
 *  oferece o encaixe só a quem tem o gesto. O aviso ao vivo faz reler. */
describe('Agenda', () => {
  let http: HttpTestingController;
  const profs = [
    { id: 1, nome: 'Dra. Ana', cor: '#2563eb', duracaoPadraoMinutos: 30, ativo: true, registro: null, usuarioId: null, usuarioNome: null, especialidades: [] },
    { id: 2, nome: 'Dr. Bruno', cor: '#16a34a', duracaoPadraoMinutos: 30, ativo: true, registro: null, usuarioId: null, usuarioNome: null, especialidades: [] }
  ];
  const consulta = (o: Partial<Consulta>): Consulta => ({
    id: 10, profissionalId: 1, profissionalNome: 'Dra. Ana', profissionalCor: '#2563eb', pacienteId: 5, pacienteNome: 'Júlia',
    pacienteTelefone: null, tipoConsultaId: null, tipoConsultaNome: null, inicio: '2030-03-11T09:00', fim: '2030-03-11T09:30',
    estado: 'agendada', encaixe: false, observacao: null, origemId: null, remarcadaParaId: null, retornoDeId: null, retornoAte: null, ...o
  });

  function abrir(gestos: string[]) {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthServico).usuario.set({ id: 1, nome: 'Rita', email: 'r@x', papel: 'recepcionista', permissoes: gestos } as never);
    const f = TestBed.createComponent(Agenda);
    f.componentInstance.data.set('2030-03-11');
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/profissionais`).flush(profs);
    http.expectOne(r => r.url === `${API}/tipos-consulta`).flush([]);
    responder([consulta({}), consulta({ id: 11, estado: 'cancelada', pacienteNome: 'Cancelado' })]);
    f.detectChanges();
    return f;
  }
  function responder(consultas: Consulta[]) {
    http.expectOne(r => r.url === `${API}/consultas` && r.params.get('de') === '2030-03-11').flush(consultas);
    for (const p of profs) {
      http.expectOne(r => r.url === `${API}/profissionais/${p.id}/horarios`).flush({
        profissionalId: p.id, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0,
        dias: [{ data: '2030-03-11', horarios: [{ inicio: '08:00', fim: '08:30' }] }]
      });
    }
  }
  afterEach(() => { http?.verify(); http = undefined as never; });

  it('dia mostra os profissionais lado a lado, os livres e só as consultas que ocupam', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelectorAll('.cab').length).toBe(2);
    expect(el.querySelectorAll('.livre').length).toBe(2);
    const blocos = el.querySelectorAll('.consulta');
    expect(blocos.length).toBe(1);
    expect(blocos[0].textContent).toContain('Júlia');
    expect(el.textContent).not.toContain('Cancelado');
  });

  it('conflito no 409 oferece encaixe a quem pode, e o encaixe vai como pedido explícito', () => {
    const f = abrir(['ver_agenda', 'agendar', 'forcar_encaixe']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '09:00');
    http.expectOne(r => r.url === `${API}/profissionais/1/horarios`).flush({ profissionalId: 1, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0, dias: [] });
    c.escolherPaciente({ id: 5, nome: 'Júlia', telefone: null, dataNascimento: null, ativo: true });
    c.marcar();
    http.expectOne(r => r.url === `${API}/consultas` && r.method === 'POST').flush(
      { erro: 'O horário tem conflito.', conflitos: [{ motivo: 'ocupado', descricao: 'Já há consulta nesse horário.', com: null }] },
      { status: 409, statusText: 'Conflict' });
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('Já há consulta nesse horário.');
    expect(c.ofereceEncaixe()).toBeTrue();
    c.marcar(true);
    const req = http.expectOne(r => r.url === `${API}/consultas` && r.method === 'POST');
    expect(req.request.body.forcarEncaixe).toBeTrue();
    expect(req.request.body.inicio).toBe('2030-03-11T09:00');
  });

  it('sem o gesto de encaixe, o conflito não oferece forçar; quem só vê não marca', () => {
    const f = abrir(['ver_agenda']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '09:00');
    expect(c.painel()).toBeNull();
    expect(c.ofereceEncaixe()).toBeFalse();
  });

  it('o aviso ao vivo de um profissional visível faz reler a agenda', () => {
    const f = abrir(['ver_agenda']);
    TestBed.inject(AoVivoServico).agenda$.next(2);
    responder([consulta({ id: 12, pacienteNome: 'Nova' })]);
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('Nova');
  });

  it('se a agenda não carrega, avisa com "tentar de novo" e não mostra o dia como vazio', () => {
    const f = abrir(['ver_agenda']);
    const c = f.componentInstance;
    c.carregar();
    http.expectOne(r => r.url === `${API}/consultas`).flush({ erro: 'Fora do ar.' }, { status: 500, statusText: 'Erro' });
    http.match(r => r.url.includes('/horarios')); // cancelados junto com a falha
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.erro-carga')?.textContent).toContain('A agenda não carregou');
    expect(el.textContent).not.toContain('Sem horários neste dia');
    expect(el.querySelectorAll('.consulta').length).toBe(0);
  });

  it('a situação aparece com ícone e texto, nunca só pela cor', () => {
    const f = abrir(['ver_agenda']);
    const card: HTMLElement = f.nativeElement.querySelector('.consulta');
    expect(card.querySelector('.pilula-situacao svg')).toBeTruthy();
    expect(card.textContent).toContain('Agendada');
  });

  it('o que já passou fica esmaecido e a linha do agora mostra a hora', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const c = f.componentInstance;
    c.hojeIso.set('2030-03-11');
    c.agora.set(10 * 60 + 15);
    f.detectChanges();
    expect(c.passou({ inicio: '2030-03-11T09:00', fim: '2030-03-11T09:30' })).toBeTrue();
    expect(c.passou({ inicio: '2030-03-11T10:00', fim: '2030-03-11T10:30' })).toBeFalse();
    expect(c.passou({ inicio: '2030-03-10T15:00', fim: '2030-03-10T15:30' })).toBeTrue();
    expect(c.passou({ inicio: '2030-03-11T09:00', fim: '2030-03-11T09:30', estado: 'aguardando' })).toBeFalse();
    const col = c.colunasVisiveis()[0];
    expect(c.sombraPassado(col)).toBeGreaterThan(0);
    expect(c.sombraPassado({ ...col, data: '2030-03-12' })).toBeNull();
    expect(c.sombraPassado({ ...col, data: '2030-03-10' })).toBe(c.alturaTotal());
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.agora-hora')?.textContent).toContain('10:15');
    expect(el.querySelector('.passado-sombra')).not.toBeNull();
  });

  it('semana começa na segunda', () => {
    expect(inicioDaSemana('2030-03-17')).toBe('2030-03-11'); // domingo
    expect(inicioDaSemana('2030-03-13')).toBe('2030-03-11');
    expect(somarDias('2030-02-28', 1)).toBe('2030-03-01');
  });

  it('marcar começa pelo paciente, oferece os próximos livres clicáveis e mostra a hora de término', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '');
    const req = http.expectOne(r => r.url === `${API}/profissionais/1/horarios`);
    expect(req.request.params.get('de')).toBe('2030-03-11');
    expect(req.request.params.get('ate')).toBe('2030-03-24');
    req.flush({ profissionalId: 1, duracaoMinutos: 40, antecedenciaMinimaMinutos: 0, dias: [
      { data: '2030-03-11', horarios: [{ inicio: '14:00', fim: '14:40' }] },
      { data: '2030-03-12', horarios: [{ inicio: '08:00', fim: '08:40' }, { inicio: '08:40', fim: '09:20' }] }
    ] });
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const titulos = [...el.querySelectorAll('.painel-lateral h3')].map(h => h.textContent?.trim());
    expect(titulos.slice(0, 3)).toEqual(['Paciente', 'Com quem', 'Quando']);
    const opcoes = [...el.querySelectorAll<HTMLButtonElement>('.livre-opcao')];
    expect(opcoes.length).toBe(3);
    expect(opcoes[1].textContent).toContain('08:00');
    opcoes[1].click(); f.detectChanges();
    const m = (c.painel() as { tipo: 'marcar'; m: { coluna: { data: string }; hora: string } }).m;
    expect(m.coluna.data).toBe('2030-03-12');
    expect(m.hora).toBe('08:00');
    expect(opcoes[1].getAttribute('aria-pressed')).toBe('true');
    expect(el.querySelector('.termino')!.textContent).toContain('08:00 às 08:40');
    // hora digitada fora dos livres: término pela duração que o servidor usa
    c.campoMarcacao('hora', '10:10'); f.detectChanges();
    expect(el.querySelector('.termino')!.textContent).toContain('10:10 às 10:50');
  });

  it('marcar abre em modal largo com resumo fixo; sem paciente o erro aparece no campo; Enter confirma', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '09:00');
    http.expectOne(r => r.url === `${API}/profissionais/1/horarios`).flush({ profissionalId: 1, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0, dias: [] });
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const modal = el.querySelector('.painel-lateral.modal-largo') as HTMLElement;
    expect(modal.getAttribute('aria-modal')).toBe('true');
    expect(el.querySelector('.resumo-marcacao')!.textContent).toContain('Falta escolher');
    expect(el.querySelector('.resumo-marcacao .horario')!.textContent).toContain('09:00 – 09:30');
    // Enter num campo comum tenta marcar: sem paciente, nada vai ao servidor e o erro fica no campo.
    const tipo = el.querySelector('#mtipo') as HTMLElement;
    const sel = document.createElement('input'); modal.querySelector('.painel-lateral-corpo')!.appendChild(sel);
    sel.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    f.detectChanges();
    expect(el.querySelector('#erro-mpac')?.textContent).toContain('Escolha o paciente');
    expect(el.querySelector('#mbusca')!.getAttribute('aria-invalid')).toBe('true');
    http.expectNone(`${API}/consultas`);
    expect(tipo).toBeTruthy();
    // Com paciente, o erro some e o Enter manda a marcação.
    c.escolherPaciente({ id: 5, nome: 'Júlia', telefone: null, dataNascimento: null, ativo: true }); f.detectChanges();
    expect(el.querySelector('#erro-mpac')).toBeNull();
    expect(el.querySelector('.resumo-marcacao')!.textContent).toContain('Júlia');
    sel.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    const req = http.expectOne(`${API}/consultas`);
    expect(req.request.body.pacienteId).toBe(5);
    // Enter na observação é quebra de linha, não envio.
    const obs = el.querySelector('#mobs') as HTMLTextAreaElement;
    obs.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    http.expectNone(`${API}/consultas`);
  });

  it('buscar paciente destaca as consultas dele no dia e leva às próximas', async () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const c = f.componentInstance;
    const el: HTMLElement = f.nativeElement;
    c.digitarBuscaAgenda('julia');
    f.detectChanges();
    expect(el.querySelectorAll('.consulta.achado').length).toBe(1);
    expect(el.querySelector('.legenda')!.textContent).toContain('1 consulta de "julia"');
    await new Promise(r => setTimeout(r, 300));
    http.expectOne(r => r.url === `${API}/pacientes`).flush([{ id: 5, nome: 'Júlia Lima', telefone: null, dataNascimento: null, ativo: true }]);
    f.detectChanges();
    (el.querySelector('.busca-agenda-lista li button') as HTMLButtonElement).click();
    http.expectOne(`${API}/pacientes/5`).flush({ paciente: { id: 5, nome: 'Júlia Lima', telefone: null }, conversas: null,
      consultas: [{ id: 10, inicio: '2999-01-05T09:00', profissionalNome: 'Dra. Bia', estado: 'agendada', encaixe: false },
                  { id: 9, inicio: '2020-01-05T09:00', profissionalNome: 'Dra. Bia', estado: 'atendida', encaixe: false }] });
    f.detectChanges();
    const lista = el.querySelector('.busca-agenda-lista')!;
    expect(lista.querySelectorAll('li').length).toBe(1);
    expect(lista.textContent).toContain('Dra. Bia');
    expect(lista.textContent).toContain('Marcar para Júlia');
  });

  it('sem horário livre à vista, diz o que fazer em vez de só pedir a hora', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '');
    http.expectOne(r => r.url === `${API}/profissionais/1/horarios`).flush({ profissionalId: 1, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0, dias: [] });
    f.detectChanges();
    expect(f.nativeElement.textContent).toContain('Nenhum horário livre nos próximos 14 dias');
  });

  it('trocar o profissional relê os livres dele', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '');
    http.expectOne(r => r.url === `${API}/profissionais/1/horarios`).flush({ profissionalId: 1, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0, dias: [] });
    c.mudarProfissionalDaMarcacao(2);
    http.expectOne(r => r.url === `${API}/profissionais/2/horarios`).flush({ profissionalId: 2, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0, dias: [] });
  });

  it('horário escolhido num livre se apaga ao trocar o profissional (pode não estar livre com o outro)', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const c = f.componentInstance;
    c.abrirMarcacao(c.colunas()[0], '');
    http.expectOne(r => r.url === `${API}/profissionais/1/horarios`).flush({ profissionalId: 1, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0,
      dias: [{ data: '2030-03-12', horarios: [{ inicio: '09:00', fim: '09:30' }] }] });
    c.escolherLivre({ data: '2030-03-12', inicio: '09:00', fim: '09:30' });
    c.mudarProfissionalDaMarcacao(2);
    http.expectOne(r => r.url === `${API}/profissionais/2/horarios`).flush({ profissionalId: 2, duracaoMinutos: 20, antecedenciaMinimaMinutos: 0, dias: [] });
    expect((c.painel() as { m: { hora: string } }).m.hora).toBe('');
  });

  const semAcoes = { aprovar: false, confirmar: false, chegou: false, chamar: false, desfazerChegada: false, encerrar: false,
    atendida: false, faltou: false, remarcar: false, cancelar: false, marcarDeNovo: false };
  function abrirPainelDaConsulta(f: ReturnType<typeof abrir>, acoes: Partial<typeof semAcoes>, extra: object = {}) {
    f.componentInstance.abrirConsulta(consulta({}));
    http.expectOne(`${API}/consultas/10`).flush({ consulta: consulta({ pacienteTelefone: '84999990000' }), historico: [], acoes: { ...semAcoes, ...acoes }, ...extra });
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }
  const botoes = (el: HTMLElement) => [...el.querySelectorAll('.acoes-consulta button, .acoes-consulta a')].map(b => b.textContent?.trim());

  it('painel da consulta mostra só as ações que o servidor libera, com WhatsApp quando há conversa', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el = abrirPainelDaConsulta(f, { confirmar: true, remarcar: true, cancelar: true, faltou: true }, { conversaId: 7 });
    expect(botoes(el)).toEqual(['Confirmar', 'Remarcar', 'Faltou', 'Cancelar consulta']);
    expect(el.querySelector('#acao-whatsapp')!.getAttribute('href')).toBe('/conversas?id=7');
  });

  it('o painel da consulta oferece WhatsApp e Ligar; sem conversa, diz que ainda não há', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    let el = abrirPainelDaConsulta(f, {}, { conversaId: 7 });
    const contato = el.querySelector('.contato-paciente')!;
    expect(contato.querySelector('#acao-whatsapp')?.textContent?.trim()).toBe('WhatsApp');
    expect(contato.querySelector('#acao-ligar')?.getAttribute('href')).toBe('tel:+5584999990000');
    f.componentInstance.fechar(); f.detectChanges();
    el = abrirPainelDaConsulta(f, {});
    expect(el.querySelector('#acao-whatsapp')).toBeNull();
    expect(el.querySelector('.contato-paciente')?.textContent).toContain('Ainda não há conversa no WhatsApp');
  });

  it('Ver ficha abre a ficha rápida sobre o painel; Escape fecha só a ficha', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el = abrirPainelDaConsulta(f, { faltou: true });
    const botao = [...el.querySelectorAll('button')].find(b => b.textContent?.includes('Ver ficha do paciente')) as HTMLButtonElement;
    botao.click(); f.detectChanges();
    http.expectOne(`${API}/pacientes/5`).flush({ paciente: { id: 5, nome: 'Júlia', telefone: null, observacao: null }, consultas: [], conversas: null });
    f.detectChanges();
    expect(el.querySelector('app-ficha-rapida')?.textContent).toContain('Júlia');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })); f.detectChanges();
    expect(el.querySelector('app-ficha-rapida')).toBeNull();
    expect(el.querySelector('.painel-lateral')).not.toBeNull();
  });

  it('sem ação liberada e sem conversa, não há seção de ações', () => {
    const f = abrir(['ver_agenda']);
    const el = abrirPainelDaConsulta(f, {});
    expect(el.querySelector('.acoes-consulta')).toBeNull();
  });

  it('Faltou e Cancelar pedem confirmação antes de mudar; Escape volta', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el = abrirPainelDaConsulta(f, { faltou: true, cancelar: true });
    (el.querySelector('#acao-cancelar') as HTMLButtonElement).click(); f.detectChanges();
    const conf = el.querySelector('.acoes-consulta .confirmar')!;
    expect(conf.textContent).toContain('Cancelar a consulta de');
    conf.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })); f.detectChanges();
    expect(el.querySelector('.acoes-consulta .confirmar')).toBeNull();
    (el.querySelector('#acao-faltou') as HTMLButtonElement).click(); f.detectChanges();
    (el.querySelector('#conf-faltou') as HTMLButtonElement).click();
    const req = http.expectOne(`${API}/consultas/10/estado`);
    expect(req.request.body.estado).toBe('faltou');
  });

  it('ao cancelar, o painel mostra o horário livre e oferece a quem da lista combina, ali mesmo', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el = abrirPainelDaConsulta(f, { cancelar: true });
    (el.querySelector('#acao-cancelar') as HTMLButtonElement).click(); f.detectChanges();
    [...el.querySelectorAll('.confirmar button')].find(b => b.textContent?.includes('Cancelar consulta'))!.dispatchEvent(new Event('click'));
    http.expectOne(`${API}/consultas/10/estado`).flush(consulta({ estado: 'cancelada' }));
    http.expectOne(`${API}/consultas/10`).flush({ consulta: consulta({ estado: 'cancelada' }), historico: [], acoes: semAcoes });
    responder([consulta({ estado: 'cancelada' })]);
    const entrada = { id: 3, posicao: 1, pacienteId: 8, paciente: 'Mário Manhã', telefone: null, profissionalId: 1, profissional: 'Dra. Ana',
      especialidadeId: null, especialidade: null, dias: [1, 2, 3, 4, 5], turno: 'manha', estado: 'aguardando', observacao: null, desde: '2030-03-01T10:00', consultaId: null };
    const vaga = { id: 7, profissionalId: 1, profissional: 'Dra. Ana', inicio: '2030-03-11T09:00', fim: '2030-03-11T09:30', estado: 'aberta', consultaId: null, ofertas: [] };
    http.expectOne(`${API}/lista-espera/vagas/da-consulta/10`).flush({ ativa: true, vaga, candidatos: [entrada], motivo: null });
    f.detectChanges();
    const sec = el.querySelector('.vaga-livre')!;
    expect(sec.textContent).toContain('Horário livre');
    expect(sec.textContent).toContain('Mário Manhã');
    expect(sec.textContent).toContain('Dias úteis, de manhã');
    (sec.querySelector('.candidatos-vaga button') as HTMLButtonElement).click();
    const o = http.expectOne(`${API}/lista-espera/vagas/7/ofertar`);
    expect(o.request.body).toEqual({ entradaId: 3 });
    const oferta = { id: 1, entradaId: 3, paciente: 'Mário Manhã', estado: 'ofertada', origem: 'manual', prazo: '2030-03-10T12:00', motivo: null, quando: '2030-03-10T11:00', por: 'Rita' };
    o.flush({ ...vaga, ofertas: [oferta] });
    http.expectOne(`${API}/lista-espera/vagas/da-consulta/10`).flush({ ativa: true, vaga: { ...vaga, ofertas: [oferta] }, candidatos: [], motivo: null });
    f.detectChanges();
    expect(el.querySelector('.vaga-livre')!.textContent).toContain('Oferecida a Mário Manhã');
    expect(el.querySelector('.vaga-livre')!.textContent).toContain('Resposta até 12:00');
  });

  it('cancelamento sem vaga (lista desligada) explica o motivo no painel', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el = abrirPainelDaConsulta(f, { cancelar: true });
    f.componentInstance.mudarEstado('cancelada');
    http.expectOne(`${API}/consultas/10/estado`).flush(consulta({ estado: 'cancelada' }));
    http.expectOne(`${API}/consultas/10`).flush({ consulta: consulta({ estado: 'cancelada' }), historico: [], acoes: semAcoes });
    responder([consulta({ estado: 'cancelada' })]);
    http.expectOne(`${API}/lista-espera/vagas/da-consulta/10`).flush({ ativa: false, vaga: null, candidatos: [], motivo: 'A lista de espera está desligada: o horário ficou livre na agenda.' });
    f.detectChanges();
    expect(el.querySelector('.vaga-livre')!.textContent).toContain('A lista de espera está desligada');
  });

  it('Remarcar mostra os próximos livres do profissional e um clique leva à confirmação de/para', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el = abrirPainelDaConsulta(f, { remarcar: true });
    [...el.querySelectorAll<HTMLButtonElement>('.acoes-consulta button')].find(b => b.textContent?.trim() === 'Remarcar')!.click();
    http.expectOne(r => r.url === `${API}/profissionais/1/horarios`).flush({ profissionalId: 1, duracaoMinutos: 30, antecedenciaMinimaMinutos: 0,
      dias: [{ data: '2030-03-14', horarios: [{ inicio: '15:00', fim: '15:30' }] }] });
    f.detectChanges();
    (el.querySelector('.remarcar-aqui .livre-opcao') as HTMLButtonElement).click(); f.detectChanges();
    const p = f.componentInstance.painel() as { tipo: string; r: { hora: string; coluna: { data: string } } };
    expect(p.tipo).toBe('remarcar');
    expect(p.r.coluna.data).toBe('2030-03-14');
    expect(p.r.hora).toBe('15:00');
  });

  it('na sala: Chamar direto do painel', () => {
    const f = abrir(['ver_agenda', 'agendar']);
    const el = abrirPainelDaConsulta(f, { chamar: true, encerrar: true, desfazerChegada: true });
    expect(botoes(el)).toEqual(['Chamar', 'Encerrar atendimento', 'Desfazer chegada']);
    [...el.querySelectorAll<HTMLButtonElement>('.acoes-consulta button')][0].click();
    expect(http.expectOne(`${API}/consultas/10/chamar`).request.method).toBe('POST');
  });
});
