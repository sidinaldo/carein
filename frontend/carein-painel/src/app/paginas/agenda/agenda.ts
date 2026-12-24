import { Component, ElementRef, OnDestroy, OnInit, computed, effect, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { NgTemplateOutlet } from '@angular/common';
import { Observable, Subscription, forkJoin, merge, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ConsultasServico } from '../../nucleo/servicos/consultas.servico';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { GradeServico } from '../../nucleo/servicos/grade.servico';
import { PacientesServico } from '../../nucleo/servicos/pacientes.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { AgendaImportadaServico } from '../../nucleo/servicos/agenda-importada.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import {
  ConflitoDeAgenda, Consulta, ConsultaDetalhe, ConsultaDoPaciente, NovaConsulta, OfertaDeHorarios, PacienteResumo, Profissional, TipoConsulta,
  EntradaLista, VagaDaConsulta
} from '../../nucleo/modelos';
import { ListaEsperaServico } from '../../nucleo/servicos/lista-espera.servico';
import { erroAo } from '../../nucleo/erros';
import { Situacao, rotuloSituacao } from '../../nucleo/ui/situacao';
import { CampoData, CampoHora } from '../../nucleo/ui/campos-data-hora';
import { FecharComEscape } from '../../nucleo/ui/fechar-com-escape';
import { avisoTelefone, linkTel, preferenciaLegivel, quandoBr, telefoneBr } from '../../nucleo/ui/texto';
import { teclaDeAtalho } from '../../nucleo/ui/atalhos';
import { PrenderFoco } from '../../nucleo/ui/prender-foco';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { PERGUNTA_DESCARTAR } from '../../nucleo/ui/formulario';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { FichaRapida } from '../../nucleo/ui/ficha-rapida';

type Visao = 'dia' | 'semana';

/** Uma coluna da grade: um profissional num dia. */
export interface Coluna { chave: string; titulo: string; subtitulo: string; data: string; profissionalId: number; cor: string; }
/** A coluna como é desenhada: `vazia` = sem consulta e sem horário livre (vai estreita e, no dia, para o fim). */
export interface ColunaVisivel extends Coluna { vazia: boolean; }

/** Um bloco desenhado: posição em minutos desde o topo e a faixa (encaixes lado a lado). */
interface Bloco { consulta: Consulta; topo: number; altura: number; faixa: number; faixas: number; }

const semAcento = (t: string) => t.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();

interface Marcacao {
  coluna: Coluna; hora: string; tipoId: number | null; observacao: string;
  busca: string; resultados: PacienteResumo[]; paciente: PacienteResumo | null;
  novo: boolean; novoNome: string; novoTelefone: string; retornoDeId: number | null;
  /** Especialidade da marcação ("Todas" = null); o profissional é escolhido entre os que a atendem. */
  especialidadeId: number | null;
  /** Próximos horários livres do profissional (servidor); null = carregando. */
  livres: LivreDaMarcacao[] | null;
  /** Duração em minutos que o servidor usa para o tipo escolhido (ou a padrão do profissional). */
  duracao: number | null;
}
/** Um horário livre oferecido no painel de marcar. */
export interface LivreDaMarcacao { data: string; inicio: string; fim: string; }
/** Quantos horários livres o painel de marcar oferece, e em quantos dias procura. */
const LIVRES_NA_MARCACAO = 8;
const DIAS_DE_PROCURA = 14;

interface Remarcando { consulta: Consulta; coluna: Coluna; hora: string; motivo: string; }

type Painel =
  | { tipo: 'marcar'; m: Marcacao }
  | { tipo: 'consulta'; d: ConsultaDetalhe }
  | { tipo: 'remarcar'; r: Remarcando };

const PX_POR_MIN = 1.6;
const PASSO = 15;
const DIAS = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];
const DIAS_LONGOS = ['Domingo', 'Segunda-feira', 'Terça-feira', 'Quarta-feira', 'Quinta-feira', 'Sexta-feira', 'Sábado'];
const MESES = ['janeiro', 'fevereiro', 'março', 'abril', 'maio', 'junho', 'julho', 'agosto', 'setembro', 'outubro', 'novembro', 'dezembro'];
/** A ordem da legenda: do que pede ação da recepção ao que já passou. */
const ORDEM_LEGENDA = ['solicitada', 'agendada', 'confirmada', 'aguardando', 'em_atendimento', 'atendida', 'faltou'];
const ESTADOS_LEMBRETE: Record<string, string> = {
  pendente: 'Aguardando', enviando: 'Enviando', enviado: 'Enviado', descartado: 'Não sai', falhou: 'Falhou', incerto: 'Incerto'
};

/** ===================== A AGENDA DA RECEPÇÃO (Fase 2, bloco 7) =====================
 *  Dia (todos os profissionais lado a lado) ou semana (um profissional). Os horários livres vêm do
 *  motor de slots; clicar num deles marca. Clicar fora deles também abre a marcação: o servidor diz
 *  o conflito e, a quem pode, oferece o encaixe. Arrastar uma consulta remarca, com confirmação.
 *
 *  A tela não decide nada: conflito, encaixe, estado e permissão são do servidor. Ao vivo pelo
 *  SignalR — outra recepcionista marcou, a grade relê.
 *  ====================================================================================== */
@Component({
  selector: 'app-agenda',
  host: { '(document:keydown)': 'atalho($event)', '(document:click)': 'cliqueFora($event)' },
  imports: [FormsModule, RouterLink, NgTemplateOutlet, Situacao, CampoData, CampoHora, FecharComEscape, PrenderFoco, FichaRapida, TrazerParaVista],
  templateUrl: './agenda.html',
  styleUrl: './agenda.css'
})
export class Agenda implements OnInit, OnDestroy {
  private consultas_ = inject(ConsultasServico);
  private cadastros = inject(CadastrosServico);
  private grade = inject(GradeServico);
  private pacientes = inject(PacientesServico);
  private aoVivo = inject(AoVivoServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  private listaEspera = inject(ListaEsperaServico);
  auth = inject(AuthServico);
  private rota = inject(ActivatedRoute);
  /** Pedido que veio de outra tela (Início): `?marcar=1` abre a marcação no próximo livre depois da carga. */
  private depoisDaCarga: (() => void) | null = null;

  visao = signal<Visao>('dia');
  data = signal(hojeLocal());
  profissionais = signal<Profissional[]>([]);
  tipos = signal<TipoConsulta[]>([]);
  /** Semana: o profissional. Dia: filtro (null = todos). */
  profissionalId = signal<number | null>(null);
  tipoId = signal<number | null>(null);
  /** Especialidade escolhida: só os turnos dela (e os de "Todas") oferecem horário, e a marcação leva ela. */
  especialidadeId = signal<number | null>(null);
  especialidadesDaClinica = computed(() => {
    const vistas = new Map<number, string>();
    for (const p of this.profissionais()) for (const e of p.especialidades) vistas.set(e.id, e.nome);
    return [...vistas].map(([id, nome]) => ({ id, nome })).sort((a, b) => a.nome.localeCompare(b.nome, 'pt-BR'));
  });

  consultas = signal<Consulta[]>([]);
  livres = signal<Record<string, { inicio: string; fim: string }[]>>({});
  carregando = signal(false);
  /** A agenda não carregou: a grade não finge que o dia está vazio. */
  erroCarga = signal('');
  painel = signal<Painel | null>(null);
  conflitos = signal<ConflitoDeAgenda[]>([]);
  erroPainel = signal('');
  enviando = signal(false);
  arrastando = signal<Consulta | null>(null);
  alvoArraste = signal<{ chave: string; minutos: number } | null>(null);

  private importada = inject(AgendaImportadaServico);
  readonly podeImportar = this.auth.pode('configurar_clinica');
  /** Consultas importadas cujos lembretes esperam o dono conferir. */
  agendaParada = signal(0);
  podeAgendar = computed(() => this.auth.pode('agendar'));
  aoVivoLigado = computed(() => this.aoVivo.conectado());
  podeEncaixe = computed(() => this.auth.pode('forcar_encaixe'));
  podeCadastrar = computed(() => this.auth.pode('gerenciar_pacientes'));

  colunas = computed<Coluna[]>(() => {
    const profs = this.profissionais();
    if (this.visao() === 'semana') {
      const p = profs.find(x => x.id === this.profissionalId()) ?? profs[0];
      if (!p) return [];
      const seg = inicioDaSemana(this.data());
      return Array.from({ length: 7 }, (_, i) => {
        const d = somarDias(seg, i);
        return { chave: `${p.id}|${d}`, titulo: `${DIAS[diaDaSemana(d)]} ${d.slice(8)}/${d.slice(5, 7)}`, subtitulo: p.nome, data: d, profissionalId: p.id, cor: p.cor };
      });
    }
    const filtro = this.profissionalId();
    const esp = this.especialidadeId();
    return profs.filter(p => (filtro === null || p.id === filtro) && (esp === null || p.especialidades.some(e => e.id === esp)))
      .map(p => ({ chave: `${p.id}|${this.data()}`, titulo: p.nome, subtitulo: '', data: this.data(), profissionalId: p.id, cor: p.cor }));
  });

  /** A faixa de horas desenhada: do primeiro ao último horário com algo, com folga; 07h–19h no vazio. */
  faixa = computed(() => {
    let ini = 7 * 60, fim = 19 * 60;
    const mins: number[] = [];
    for (const lista of Object.values(this.livres())) for (const h of lista) mins.push(paraMin(h.inicio), paraMin(h.fim));
    for (const c of this.consultas()) mins.push(paraMin(c.inicio.slice(11)), paraMin(c.fim.slice(11)) || 24 * 60);
    if (mins.length) { ini = Math.min(ini, Math.floor(Math.min(...mins) / 60) * 60); fim = Math.max(fim, Math.ceil(Math.max(...mins) / 60) * 60); }
    return { ini, fim };
  });
  horas = computed(() => {
    const { ini, fim } = this.faixa();
    const r: string[] = [];
    for (let m = ini; m < fim; m += 60) r.push(deMin(m));
    return r;
  });
  alturaTotal = computed(() => (this.faixa().fim - this.faixa().ini) * PX_POR_MIN);
  celulas = computed(() => {
    const { ini, fim } = this.faixa();
    const r: number[] = [];
    for (let m = ini; m < fim; m += PASSO) r.push(m);
    return r;
  });

  /** As consultas que ocupam, por coluna, com as faixas dos encaixes lado a lado. */
  blocos = computed(() => {
    const porColuna: Record<string, Bloco[]> = {};
    const ini = this.faixa().ini;
    for (const col of this.colunas()) {
      const lista = this.consultas()
        .filter(c => c.profissionalId === col.profissionalId && c.inicio.slice(0, 10) === col.data && ocupa(c.estado))
        .sort((a, b) => a.inicio.localeCompare(b.inicio));
      const blocos: Bloco[] = [];
      let grupo: Bloco[] = [];
      let fimGrupo = -1;
      for (const c of lista) {
        const t = paraMin(c.inicio.slice(11)), f = c.fim.slice(0, 10) === col.data ? paraMin(c.fim.slice(11)) : 24 * 60;
        if (t >= fimGrupo) { fecharGrupo(grupo); grupo = []; }
        const usadas = new Set(grupo.filter(b => b.topo + b.altura > (t - ini) * PX_POR_MIN).map(b => b.faixa));
        let faixa = 0;
        while (usadas.has(faixa)) faixa++;
        const b: Bloco = { consulta: c, topo: (t - ini) * PX_POR_MIN, altura: Math.max((f - t) * PX_POR_MIN, 22), faixa, faixas: 1 };
        grupo.push(b); blocos.push(b);
        fimGrupo = Math.max(fimGrupo, f);
      }
      fecharGrupo(grupo);
      porColuna[col.chave] = blocos;
    }
    return porColuna as Record<string, Bloco[] | undefined>;
  });

  /** As colunas na ordem e largura de tela. No DIA, quem não tem nada no dia vai para o fim, estreito
   *  (no celular a grade abre em quem tem agenda). Na SEMANA a ordem dos dias não muda. Enquanto
   *  carrega, ou se nada tem conteúdo (feriado, domingo), ninguém encolhe. */
  colunasVisiveis = computed<ColunaVisivel[]>(() => {
    const cols = this.colunas(), blocos = this.blocos(), livres = this.livres();
    const cheia = (c: Coluna) => (blocos[c.chave]?.length ?? 0) > 0 || (livres[c.chave]?.length ?? 0) > 0;
    const alguma = !this.carregando() && !this.erroCarga() && cols.some(cheia);
    const r = cols.map(c => ({ ...c, vazia: alguma && !cheia(c) }));
    return this.visao() === 'dia' ? [...r.filter(c => !c.vazia), ...r.filter(c => c.vazia)] : r;
  });
  gradeColunas = computed(() => 'var(--col-hora) ' + this.colunasVisiveis().map(c => c.vazia ? 'var(--col-vazia)' : 'var(--col-normal)').join(' '));
  filtrosAbertos = signal(false);
  private grade_ = viewChild<ElementRef<HTMLElement>>('gradeEl');
  private ordemAnterior = '';
  /** Quando a ordem das colunas muda (quem não tem nada foi para o fim), a grade volta ao início: no
   *  celular o encaixe da rolagem seguraria a coluna vazia na tela. */
  private voltaAoInicio = effect(() => {
    const ordem = this.colunasVisiveis().map(c => c.chave + (c.vazia ? '-' : '')).join(','), el = this.grade_()?.nativeElement;
    if (el && ordem !== this.ordemAnterior) { this.ordemAnterior = ordem; requestAnimationFrame(() => el.scrollTo({ left: 0 })); }
  });

  /** A legenda com a contagem do que está na tela, por estado (só o que aparece na grade). */
  resumo = computed(() => {
    const n: Record<string, number> = {};
    for (const lista of Object.values(this.blocos())) for (const b of lista ?? []) n[b.consulta.estado] = (n[b.consulta.estado] ?? 0) + 1;
    const estados = ORDEM_LEGENDA.filter(e => n[e]).concat(Object.keys(n).filter(e => !ORDEM_LEGENDA.includes(e)));
    const livres = this.colunas().reduce((t, c) => t + this.livresDe(c).length, 0);
    return { total: Object.values(n).reduce((a, b) => a + b, 0), livres, estados: estados.map(e => ({ estado: e, rotulo: this.estado(e), n: n[e] })) };
  });

  /** Ficha rápida do paciente aberta sobre o painel da consulta (sem sair da agenda). */
  fichaDe = signal<number | null>(null);
  /** Há encaixe na tela: a legenda explica a marca. */
  temEncaixe = computed(() => Object.values(this.blocos()).some(l => (l ?? []).some(b => b.consulta.encaixe)));

  // ---------------------------------------------------------------- buscar paciente na agenda
  buscaAgenda = signal('');
  resultadosAgenda = signal<PacienteResumo[]>([]);
  achado = signal<{ id: number; nome: string; telefone: string | null; proximas: ConsultaDoPaciente[] } | null>(null);
  private esperaBusca?: ReturnType<typeof setTimeout>;
  /** Quantas consultas do dia na tela são de quem foi buscado (destacadas na grade). */
  achadosNoDia = computed(() => {
    const t = semAcento(this.buscaAgenda().trim());
    if (t.length < 2) return 0;
    return Object.values(this.blocos()).reduce((n, l) => n + (l ?? []).filter(b => semAcento(b.consulta.pacienteNome).includes(t)).length, 0);
  });
  destacado(c: Consulta) { const t = semAcento(this.buscaAgenda().trim()); return t.length >= 2 && semAcento(c.pacienteNome).includes(t); }
  digitarBuscaAgenda(v: string) {
    this.buscaAgenda.set(v); this.achado.set(null);
    if (this.esperaBusca) clearTimeout(this.esperaBusca);
    if (v.trim().length < 2) { this.resultadosAgenda.set([]); return; }
    this.esperaBusca = setTimeout(() => this.pacientes.buscar(v.trim()).subscribe({
      next: r => { if (this.buscaAgenda() === v) this.resultadosAgenda.set(r.slice(0, 6)); }, error: () => { }
    }), 250);
  }
  /** Clique fora da busca fecha a lista (o texto fica, e o destaque na grade continua). */
  cliqueFora(ev: Event) {
    if (!(ev.target as HTMLElement | null)?.closest?.('.busca-agenda')) { this.resultadosAgenda.set([]); this.achado.set(null); }
  }
  limparBuscaAgenda() { this.buscaAgenda.set(''); this.resultadosAgenda.set([]); this.achado.set(null); }
  /** Escolhido na busca: mostra as próximas consultas dele (ir até ela) ou marcar uma nova. */
  escolherNaBusca(r: PacienteResumo) {
    this.resultadosAgenda.set([]);
    this.pacientes.obter(r.id).subscribe({
      next: d => {
        const agora = `${hojeLocal()}T${deMin(minutoAgora())}`;
        const proximas = d.consultas.filter(c => c.inicio >= agora.slice(0, 10) && !['cancelada', 'remarcada', 'faltou', 'atendida'].includes(c.estado))
          .sort((a, b) => a.inicio.localeCompare(b.inicio)).slice(0, 5);
        this.achado.set({ id: r.id, nome: d.paciente.nome, telefone: d.paciente.telefone, proximas });
      },
      error: e => this.toast.erro(erroAo(e, 'buscar o paciente'))
    });
  }
  irParaConsulta(c: ConsultaDoPaciente) {
    const dia = c.inicio.slice(0, 10);
    if (dia !== this.data() || this.visao() !== 'dia') { this.visao.set('dia'); this.data.set(dia); this.carregar(); }
    this.abrirConsulta({ id: c.id } as Consulta);
    this.achado.set(null);
  }
  marcarParaAchado() {
    const a = this.achado();
    if (!a) return;
    this.limparBuscaAgenda();
    this.marcarNoProximoLivre();
    this.escolherPaciente({ id: a.id, nome: a.nome, telefone: a.telefone, dataNascimento: null, ativo: true });
  }
  quandoAchado(c: ConsultaDoPaciente) {
    const [d, h] = c.inicio.split('T');
    const r = this.rotuloDiaLivre(d);
    return `${r}${r.includes('/') ? '' : ' ' + br(d).slice(0, 5)} às ${h.slice(0, 5)}`;
  }

  /** Minuto do dia agora, para a linha do "agora". Anda sozinho a cada minuto. */
  agora = signal(minutoAgora());
  private relogio?: ReturnType<typeof setInterval>;
  hojeIso = signal(hojeLocal());

  private inscricao?: Subscription;
  private espera?: ReturnType<typeof setTimeout>;

  ngOnInit() {
    // Vindo do Início: ?data=AAAA-MM-DD abre o dia, ?consulta=ID abre a consulta, ?marcar=1 a marcação.
    const q = this.rota.snapshot.queryParamMap;
    const dataPedida = q.get('data');
    if (dataPedida && /^\d{4}-\d{2}-\d{2}$/.test(dataPedida)) this.data.set(dataPedida);
    const consultaPedida = Number(q.get('consulta'));
    if (consultaPedida > 0) this.abrirConsulta({ id: consultaPedida } as Consulta);
    const pacientePedido = Number(q.get('paciente'));
    if (q.get('marcar') === '1' && this.podeAgendar()) this.depoisDaCarga = () => {
      this.marcarNoProximoLivre();
      // Vindo da ficha do paciente: a marcação já abre com ele escolhido.
      if (pacientePedido > 0) this.pacientes.obter(pacientePedido).subscribe({
        next: d => this.escolherPaciente({ id: d.paciente.id, nome: d.paciente.nome, telefone: d.paciente.telefone, dataNascimento: d.paciente.dataNascimento, ativo: d.paciente.ativo }),
        error: () => { }
      });
    };
    if (this.podeImportar) this.importada.tela().subscribe({
      next: t => this.agendaParada.set(t.importacoes.filter(i => i.situacao === 'aguardando').reduce((n, i) => n + i.consultas, 0)), error: () => { }
    });
    this.relogio = setInterval(() => { this.agora.set(minutoAgora()); this.hojeIso.set(hojeLocal()); }, 60_000);
    this.cadastros.profissionais(false).subscribe({
      next: p => { this.profissionais.set(p); if (!this.profissionalId() && this.visao() === 'semana' && p.length) this.profissionalId.set(p[0].id); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'carregar os profissionais'))
    });
    this.cadastros.tipos(false).subscribe({ next: t => this.tipos.set(t), error: () => { } });
    this.inscricao = merge(this.aoVivo.agenda$, this.aoVivo.reconectou$).subscribe(p => {
      const visiveis = new Set(this.colunas().map(c => c.profissionalId));
      if (p === undefined || p === null || visiveis.has(p as number)) this.carregar(true);
    });
  }
  ngOnDestroy() { if (this.relogio) clearInterval(this.relogio); this.inscricao?.unsubscribe(); if (this.espera) clearTimeout(this.espera); }

  // ==================================================================== navegação
  mudarVisao(v: Visao) {
    this.visao.set(v);
    if (v === 'semana' && this.profissionalId() === null && this.profissionais().length) this.profissionalId.set(this.profissionais()[0].id);
    this.carregar();
  }
  mudarProfissional(id: number | null) { this.profissionalId.set(id); this.carregar(); }
  mudarTipo(id: number | null) { this.tipoId.set(id); this.carregar(); }
  mudarEspecialidade(id: number | null) {
    this.especialidadeId.set(id);
    // Profissional escolhido que não atende a especialidade sai do filtro (a coluna ficaria vazia).
    const p = this.profissionais().find(x => x.id === this.profissionalId());
    if (id !== null && p && !p.especialidades.some(e => e.id === id) && this.visao() === 'dia') this.profissionalId.set(null);
    this.carregar();
  }
  mudarData(d: string) { if (d) { this.data.set(d); this.carregar(); } }
  andar(sentido: number) { this.data.set(somarDias(this.data(), sentido * (this.visao() === 'semana' ? 7 : 1))); this.carregar(); }
  hoje() { this.data.set(hojeLocal()); this.carregar(); }

  titulo = computed(() => {
    if (this.visao() === 'dia') return `${DIAS[diaDaSemana(this.data())]}, ${br(this.data())}`;
    const seg = inicioDaSemana(this.data());
    return `Semana de ${br(seg)} a ${br(somarDias(seg, 6))}`;
  });

  carregar(silencioso = false) {
    const cols = this.colunas();
    if (!cols.length) { this.consultas.set([]); this.livres.set({}); return; }
    const de = cols[0].data, ate = cols[cols.length - 1].data;
    const profIds = [...new Set(cols.map(c => c.profissionalId))];
    if (!silencioso) this.carregando.set(true);
    const semana = this.visao() === 'semana';
    forkJoin({
      consultas: this.consultas_.listar(de, ate, semana ? profIds[0] : null),
      ofertas: forkJoin(profIds.map(id => this.grade.horarios(id, de, this.tipoId(), ate, this.especialidadeId())
        .pipe(catchError(() => of<OfertaDeHorarios | null>(null)))))
    }).subscribe({
      next: ({ consultas, ofertas }) => {
        const livres: Record<string, { inicio: string; fim: string }[]> = {};
        for (const o of ofertas) if (o) for (const d of o.dias) livres[`${o.profissionalId}|${d.data}`] = d.horarios;
        this.consultas.set(consultas);
        this.livres.set(livres);
        this.carregando.set(false);
        this.erroCarga.set('');
        const depois = this.depoisDaCarga; this.depoisDaCarga = null; depois?.();
      },
      error: e => {
        this.carregando.set(false);
        if (silencioso && !this.erroCarga()) { this.toast.erro(erroAo(e, 'atualizar a agenda')); return; }
        this.consultas.set([]); this.livres.set({});
        this.erroCarga.set(erroAo(e, 'carregar a agenda'));
      }
    });
  }

  // ==================================================================== desenho
  /** Título por extenso: "Sexta-feira, 18 de dezembro" / "15 a 21 de dezembro". */
  tituloLongo = computed(() => {
    const d = this.data();
    if (this.visao() === 'dia') return `${DIAS_LONGOS[diaDaSemana(d)]}, ${+d.slice(8)} de ${MESES[+d.slice(5, 7) - 1]}`;
    const seg = inicioDaSemana(d), dom = somarDias(seg, 6);
    return seg.slice(5, 7) === dom.slice(5, 7)
      ? `${+seg.slice(8)} a ${+dom.slice(8)} de ${MESES[+dom.slice(5, 7) - 1]}`
      : `${+seg.slice(8)} de ${MESES[+seg.slice(5, 7) - 1]} a ${+dom.slice(8)} de ${MESES[+dom.slice(5, 7) - 1]}`;
  });
  /** O mesmo, curto, para a barra do celular: "Sex, 18 dez" / "15–21 dez". */
  tituloCurto = computed(() => {
    const d = this.data(), mes = (x: string) => MESES[+x.slice(5, 7) - 1].slice(0, 3);
    if (this.visao() === 'dia') return `${DIAS[diaDaSemana(d)]}, ${+d.slice(8)} ${mes(d)}`;
    const seg = inicioDaSemana(d), dom = somarDias(seg, 6);
    return seg.slice(5, 7) === dom.slice(5, 7) ? `${+seg.slice(8)}–${+dom.slice(8)} ${mes(dom)}` : `${+seg.slice(8)} ${mes(seg)}–${+dom.slice(8)} ${mes(dom)}`;
  });
  ano = computed(() => this.data().slice(0, 4));
  ehHojeNaTela = computed(() => this.colunas().some(c => c.data === this.hojeIso()));
  /** Quantas consultas e livres a coluna tem, para o cabeçalho. */
  contagemDe(col: Coluna) {
    const n = (this.blocos()[col.chave] ?? []).length, l = this.livresDe(col).length;
    if (this.erroCarga()) return '—';
    if (!n && !l) return 'Sem horários neste dia';
    return `${n} ${n === 1 ? 'consulta' : 'consultas'}${l ? ` · ${l} ${l === 1 ? 'livre' : 'livres'}` : ''}`;
  }
  /** A linha do "agora": só na coluna de hoje e dentro da faixa desenhada. */
  linhaAgora(col: Coluna) {
    const { ini, fim } = this.faixa(), m = this.agora();
    return col.data === this.hojeIso() && m >= ini && m <= fim ? (m - ini) * PX_POR_MIN : null;
  }
  /** Quanto da coluna já passou (px): o dia inteiro antes de hoje, até a linha do agora hoje. */
  sombraPassado(col: Coluna): number | null {
    const hoje = this.hojeIso();
    if (col.data < hoje) return this.alturaTotal();
    if (col.data > hoje) return null;
    const { ini, fim } = this.faixa(), m = this.agora();
    if (m <= ini) return null;
    return (Math.min(m, fim) - ini) * PX_POR_MIN;
  }
  /** A consulta já terminou: o card fica esmaecido (continua clicável e legível). */
  passou(c: { inicio: string; fim: string; estado?: string }): boolean {
    // Quem está na sala ou em atendimento ainda é "agora", mesmo depois do horário marcado.
    if (c.estado === 'aguardando' || c.estado === 'em_atendimento') return false;
    const dia = c.fim.slice(0, 10), hoje = this.hojeIso();
    return dia < hoje || (dia === hoje && paraMin(this.hora(c.fim)) <= this.agora());
  }
  agoraTexto = computed(() => deMin(this.agora()));
  iniciais(nome: string) {
    const partes = nome.replace(/^(dra?|dr\(a\))\.?\s+/i, '').split(/\s+/).filter(Boolean);
    return ((partes[0]?.[0] ?? '') + (partes.length > 1 ? partes[partes.length - 1][0] : '')).toUpperCase();
  }
  topo(hora: string) { return (paraMin(hora) - this.faixa().ini) * PX_POR_MIN; }
  altura(ini: string, fim: string) { return (paraMin(fim) - paraMin(ini)) * PX_POR_MIN; }
  px(minutos: number) { return (minutos - this.faixa().ini) * PX_POR_MIN; }
  livresDe(col: Coluna) { return this.livres()[col.chave] ?? []; }
  estado(e: string) { return rotuloSituacao(e); }
  estadoLembrete(e: string) { return ESTADOS_LEMBRETE[e] ?? e; }
  hora(texto: string) { return texto.slice(11, 16); }
  br(d: string) { return br(d); }
  brHora(t: string) { return quandoBr(t); }
  fone(t: string) { return telefoneBr(t); }
  tel(t: string | null | undefined) { return linkTel(t); }
  deMin(m: number) { return deMin(m); }

  // ==================================================================== marcar
  abrirMarcacao(col: Coluna, hora: string, retorno?: Consulta, paciente?: PacienteResumo) {
    this.errosMarcacao.set({});
    if (!this.podeAgendar()) return;
    this.conflitos.set([]); this.erroPainel.set('');
    this.painel.set({ tipo: 'marcar', m: {
      coluna: col, hora, tipoId: retorno?.tipoConsultaId ?? this.tipoId(), observacao: '', busca: '', resultados: [],
      paciente: retorno ? { id: retorno.pacienteId, nome: retorno.pacienteNome, telefone: retorno.pacienteTelefone, dataNascimento: null, ativo: true } : (paciente ?? null),
      novo: false, novoNome: '', novoTelefone: '', retornoDeId: retorno?.id ?? null,
      especialidadeId: this.especialidadeId(), livres: null, duracao: null
    } });
    this.pacienteAoAbrir = retorno?.pacienteId ?? paciente?.id ?? null;
    this.carregarLivresDaMarcacao();
    // A recepção começa pelo paciente: o foco vai para a busca (retorno já vem com ele).
    if (!retorno && !paciente) setTimeout(() => document.getElementById('mbusca')?.focus());
  }
  /** Os próximos livres do profissional a partir do dia escolhido (hoje, só daqui para a frente). */
  carregarLivresDaMarcacao() {
    const p = this.painel();
    if (p?.tipo !== 'marcar') return;
    const m = p.m, hoje = this.hojeIso(), de = m.coluna.data < hoje ? hoje : m.coluna.data;
    const chave = `${m.coluna.profissionalId}|${de}|${m.tipoId}|${m.especialidadeId}`;
    this.chaveLivres = chave;
    this.livresFalhou.set('');
    this.campoMarcacaoSemBusca('livres', null);
    this.grade.horarios(m.coluna.profissionalId, de, m.tipoId, somarDias(de, DIAS_DE_PROCURA - 1), m.especialidadeId).subscribe({
      next: o => {
        if (this.chaveLivres !== chave) return;
        const agora = deMin(this.agora()), lista: LivreDaMarcacao[] = [];
        for (const d of o.dias) for (const h of d.horarios) {
          if (d.data < hoje || (d.data === hoje && h.inicio < agora)) continue;
          if (lista.length < LIVRES_NA_MARCACAO) lista.push({ data: d.data, inicio: h.inicio, fim: h.fim });
        }
        const atual = this.painel();
        if (atual?.tipo === 'marcar') this.painel.set({ tipo: 'marcar', m: { ...atual.m, livres: lista, duracao: o.duracaoMinutos } });
      },
      // Falha na busca não é "nenhum horário livre": a tela diz que não conseguiu buscar.
      error: e => { if (this.chaveLivres === chave) { this.livresFalhou.set(erroAo(e, 'buscar os horários livres')); this.campoMarcacaoSemBusca('livres', []); } }
    });
  }
  /** Frase da falha ao buscar os livres da marcação ('' = não falhou). */
  livresFalhou = signal('');
  private chaveLivres = '';
  /** Horário escolhido num livre vale para aquele profissional, especialidade e tipo: trocou, limpa. */
  private semHoraDeLivre(m: Marcacao): Marcacao { return m.livres?.some(l => this.livreEscolhido(m, l)) ? { ...m, hora: '' } : m; }
  escolherLivre(l: LivreDaMarcacao) {
    this.errosMarcacao.update(e => ({ ...e, hora: undefined }));
    const p = this.painel();
    if (p?.tipo !== 'marcar') return;
    const c = p.m.coluna;
    this.painel.set({ tipo: 'marcar', m: { ...p.m, hora: l.inicio, coluna: { ...c, data: l.data, chave: `${c.profissionalId}|${l.data}` } } });
  }
  livreEscolhido(m: Marcacao, l: LivreDaMarcacao) { return m.coluna.data === l.data && m.hora === l.inicio; }
  /** "Hoje", "Amanhã" ou "Seg 22/12". */
  rotuloDiaLivre(data: string) {
    const hoje = this.hojeIso();
    if (data === hoje) return 'Hoje';
    if (data === somarDias(hoje, 1)) return 'Amanhã';
    return quandoBr(data);
  }
  /** A hora de término: a do horário livre escolhido, ou a hora + a duração que o servidor usa. */
  terminoDaMarcacao(m: Marcacao): string | null {
    if (!m.hora || !/^\d{2}:\d{2}$/.test(m.hora)) return null;
    const livre = m.livres?.find(l => this.livreEscolhido(m, l));
    if (livre) return livre.fim;
    if (!m.duracao) return null;
    const fim = paraMin(m.hora) + m.duracao;
    return fim >= 24 * 60 ? null : deMin(fim);
  }
  /** Profissionais que atendem a especialidade da marcação (todos, sem especialidade). */
  profissionaisDaMarcacao(m: Marcacao) {
    return this.profissionais().filter(p => m.especialidadeId === null || p.especialidades.some(e => e.id === m.especialidadeId));
  }
  mudarEspecialidadeDaMarcacao(id: number | null) {
    const p = this.painel();
    if (p?.tipo !== 'marcar') return;
    this.painel.set({ tipo: 'marcar', m: { ...this.semHoraDeLivre(p.m), especialidadeId: id } });
    // Profissional que não atende a especialidade dá lugar ao primeiro que atende.
    const atual = this.profissionais().find(x => x.id === p.m.coluna.profissionalId);
    if (id !== null && atual && !atual.especialidades.some(e => e.id === id)) {
      const outro = this.profissionaisDaMarcacao({ ...p.m, especialidadeId: id })[0];
      if (outro) { this.mudarProfissionalDaMarcacao(outro.id); return; }
    }
    this.carregarLivresDaMarcacao();
  }
  /** O "+ Marcar consulta" da barra: o próximo horário livre na tela (do profissional filtrado, se
   *  houver; hoje, só daqui para a frente). Sem livre à vista, abre o painel para escolher dia e hora. */
  marcarNoProximoLivre() {
    const filtro = this.profissionalId(), hoje = this.hojeIso(), agora = deMin(this.agora());
    const cols = this.colunas().filter(c => filtro === null || c.profissionalId === filtro);
    let melhor: { col: Coluna; inicio: string } | null = null;
    for (const col of cols) for (const l of this.livresDe(col)) {
      if (col.data < hoje || (col.data === hoje && l.inicio < agora)) continue;
      if (!melhor || col.data + l.inicio < melhor.col.data + melhor.inicio) melhor = { col, inicio: l.inicio };
    }
    if (melhor) { this.abrirMarcacao(melhor.col, melhor.inicio); return; }
    const col = cols[0] ?? this.colunas()[0];
    if (col) this.abrirMarcacao({ ...col, data: col.data < hoje ? hoje : col.data, chave: `${col.profissionalId}|${col.data < hoje ? hoje : col.data}` }, '');
  }
  mudarProfissionalDaMarcacao(id: number) {
    const p = this.painel(), prof = this.profissionais().find(x => x.id === id);
    if (p?.tipo !== 'marcar' || !prof) return;
    const c = p.m.coluna;
    this.painel.set({ tipo: 'marcar', m: { ...this.semHoraDeLivre(p.m), coluna: { ...c, profissionalId: prof.id, titulo: prof.nome, subtitulo: prof.nome, cor: prof.cor, chave: `${prof.id}|${c.data}` } } });
    this.carregarLivresDaMarcacao();
  }
  clicarCelula(col: Coluna, minutos: number) { this.abrirMarcacao(col, deMin(minutos)); }

  /** Erros de preenchimento, mostrados colados no campo (o servidor ainda decide conflito e regra). */
  errosMarcacao = signal<{ paciente?: string; nome?: string; telefone?: string; hora?: string }>({});
  nomeDaMarcacao(m: Marcacao) { return m.novo ? m.novoNome.trim() : m.paciente?.nome ?? ''; }
  nomeEspecialidade(id: number | null) { return id == null ? '' : this.especialidadesDaClinica().find(e => e.id === id)?.nome ?? ''; }
  nomeTipo(id: number | null) { return id == null ? 'Consulta (duração padrão)' : this.tipos().find(t => t.id === id)?.nome ?? 'Consulta'; }
  /** Enter confirma a marcação, menos onde Enter já faz outra coisa (texto longo, busca, botão, lista). */
  enterNaMarcacao(ev: Event) {
    const p = this.painel(), alvo = ev.target as HTMLElement;
    if (p?.tipo !== 'marcar' || this.enviando() || (ev as KeyboardEvent).shiftKey) return;
    if (/^(TEXTAREA|BUTTON|A|SELECT)$/.test(alvo.tagName) || alvo.id === 'mbusca') return;
    ev.preventDefault();
    this.marcar();
  }
  campoMarcacao<K extends keyof Marcacao>(campo: K, valor: Marcacao[K]) {
    if (campo === 'hora') this.errosMarcacao.update(e => ({ ...e, hora: undefined }));
    if (campo === 'novoTelefone' || campo === 'novo') this.errosMarcacao.update(e => ({ ...e, telefone: undefined }));
    if (campo === 'novoNome' || campo === 'novo') this.errosMarcacao.update(e => ({ ...e, nome: undefined, paciente: undefined }));
    const p = this.painel();
    if (p?.tipo !== 'marcar') return;
    this.painel.set({ tipo: 'marcar', m: { ...(campo === 'tipoId' ? this.semHoraDeLivre(p.m) : p.m), [campo]: valor } });
    if (campo === 'tipoId') this.carregarLivresDaMarcacao();
    if (campo === 'busca') {
      if (this.espera) clearTimeout(this.espera);
      this.espera = setTimeout(() => this.buscarPaciente(String(valor)), 250);
    }
  }
  mudarDiaDaMarcacao(data: string) {
    const p = this.painel();
    if (p?.tipo !== 'marcar' || !data) return;
    const c = p.m.coluna;
    this.painel.set({ tipo: 'marcar', m: { ...p.m, coluna: { ...c, data, chave: `${c.profissionalId}|${data}` } } });
    this.carregarLivresDaMarcacao();
  }
  private buscarPaciente(termo: string) {
    if (termo.trim().length < 2) { this.campoMarcacaoSemBusca('resultados', []); return; }
    this.pacientes.buscar(termo.trim()).subscribe({ next: r => this.campoMarcacaoSemBusca('resultados', r.slice(0, 8)), error: () => { } });
  }
  private campoMarcacaoSemBusca<K extends keyof Marcacao>(campo: K, valor: Marcacao[K]) {
    const p = this.painel();
    if (p?.tipo === 'marcar') this.painel.set({ tipo: 'marcar', m: { ...p.m, [campo]: valor } });
  }
  escolherPaciente(p: PacienteResumo | null) {
    if (p) this.errosMarcacao.update(e => ({ ...e, paciente: undefined }));
    const atual = this.painel();
    if (atual?.tipo !== 'marcar') return;
    this.painel.set({ tipo: 'marcar', m: { ...atual.m, paciente: p, resultados: [], busca: '' } });
  }

  marcar(forcar = false) {
    const p = this.painel();
    if (p?.tipo !== 'marcar') return;
    const m = p.m;
    const erros = {
      paciente: !m.novo && !m.paciente ? 'Escolha o paciente na busca ou cadastre um novo.' : undefined,
      nome: m.novo && !m.novoNome.trim() ? 'Digite o nome do paciente.' : undefined,
      telefone: (m.novo && avisoTelefone(m.novoTelefone)) || undefined,
      hora: !m.hora ? 'Escolha um horário livre ou digite a hora.' : undefined
    };
    this.errosMarcacao.set(erros);
    const primeiro = erros.paciente ? 'mbusca' : erros.nome ? 'mnome' : erros.telefone ? 'mtel' : erros.hora ? 'mhora' : null;
    if (primeiro) { setTimeout(() => document.getElementById(primeiro)?.focus()); return; }
    const pedido: NovaConsulta = {
      profissionalId: m.coluna.profissionalId,
      pacienteId: m.novo ? null : (m.paciente?.id ?? null),
      paciente: m.novo ? { nome: m.novoNome, telefone: m.novoTelefone.trim() || null } : null,
      tipoConsultaId: m.tipoId, inicio: `${m.coluna.data}T${m.hora}`, observacao: m.observacao.trim() || null,
      forcarEncaixe: forcar, retornoDeId: m.retornoDeId, especialidadeId: m.especialidadeId
    };
    this.enviar(this.consultas_.marcar(pedido), c => `Consulta de ${c.pacienteNome} marcada${c.encaixe ? ' como encaixe' : ''}.`, 'marcar a consulta');
  }

  // ==================================================================== consulta
  /** Confirmação aberta no painel da consulta (falta e cancelamento não se desfazem). */
  confirmando = signal<'faltou' | 'cancelar' | 'encerrar' | 'recusar' | null>(null);
  /** Remarcar pelo painel: próximos livres do profissional (null = carregando). */
  remarcandoLivres = signal<LivreDaMarcacao[] | null | undefined>(undefined);
  abrirConsulta(c: Consulta) {
    this.conflitos.set([]); this.erroPainel.set(''); this.confirmando.set(null); this.remarcandoLivres.set(undefined);
    this.consultas_.obter(c.id).subscribe({
      next: d => this.painel.set({ tipo: 'consulta', d }),
      error: e => this.toast.erro(erroAo(e, 'abrir a consulta'))
    });
  }
  mudarEstado(estado: string, motivo: string | null = null) {
    const p = this.painel();
    if (p?.tipo !== 'consulta') return;
    this.consultas_.mudarEstado(p.d.consulta.id, estado, motivo).subscribe({
      next: c => {
        const era = p.d.consulta.estado === 'solicitada';
        this.toast.sucesso(era ? (c.estado === 'agendada' ? 'Pedido aprovado.' : 'Pedido recusado.') : `Consulta ${this.estado(c.estado).toLowerCase()}.`);
        this.abrirConsulta(c); this.carregar(true);
        if (!era && c.estado === 'cancelada') this.verVagaLivre(c.id);
      },
      error: e => this.erroPainel.set(erroAo(e, 'mudar a consulta'))
    });
  }
  // ==================================================================== vaga que o cancelamento abriu
  /** O horário que acabou de ficar livre e quem da lista combina com ele (vem pronto do servidor). */
  vagaLivre = signal<(VagaDaConsulta & { consultaId: number }) | null>(null);
  oferecendoA = signal<number | null>(null);
  verVagaLivre(consultaId: number) {
    this.listaEspera.vagaDaConsulta(consultaId).subscribe({
      next: v => this.vagaLivre.set({ ...v, consultaId }),
      error: () => this.vagaLivre.set(null)
    });
  }
  /** A oferta esperando resposta, se houver (automática ou feita por alguém). */
  ofertaEmAberto(v: VagaDaConsulta) { return v.vaga?.ofertas.find(o => o.estado === 'ofertada') ?? null; }
  preferencia(e: EntradaLista) { return preferenciaLegivel(e.dias, e.turno); }
  oferecerVaga(e: EntradaLista) {
    const v = this.vagaLivre();
    if (!v?.vaga || this.oferecendoA()) return;
    this.oferecendoA.set(e.id);
    this.listaEspera.ofertar(v.vaga.id, e.id).subscribe({
      next: n => {
        this.oferecendoA.set(null);
        const o = n.ofertas[n.ofertas.length - 1];
        if (o?.estado === 'nao_saiu') this.toast.erro(`A mensagem não saiu: ${o.motivo ?? ''} Ligue para ${o.paciente}.`);
        else this.toast.sucesso(`Vaga oferecida a ${e.paciente} pelo WhatsApp.`);
        this.verVagaLivre(v.consultaId);
      },
      error: x => { this.oferecendoA.set(null); this.toast.erro(erroAo(x, 'oferecer a vaga')); this.verVagaLivre(v.consultaId); }
    });
  }

  /** Chegou: o servidor só aceita no dia da consulta. */
  /** Atalhos com a consulta aberta: C = Chegou, H = Chamar (só quando o servidor libera a ação). */
  atalho(ev: KeyboardEvent) {
    const t = teclaDeAtalho(ev), p = this.painel();
    if (!t || p?.tipo !== 'consulta' || this.enviando() || this.confirmando()) return;
    if (document.querySelector('.janela-atalhos, [role=alertdialog]')) return; // ajuda ou pergunta por cima da consulta
    if (t === 'c' && p.d.acoes?.chegou) { ev.preventDefault(); this.checkIn(); }
    else if (t === 'h' && p.d.acoes?.chamar) { ev.preventDefault(); this.agirNaConsulta('chamar'); }
  }

  checkIn() {
    const p = this.painel();
    if (p?.tipo !== 'consulta') return;
    this.consultas_.checkIn(p.d.consulta.id).subscribe({
      next: c => { this.toast.sucesso('Chegada registrada: o paciente está na sala de espera.'); this.abrirConsulta(c); this.carregar(true); },
      error: e => this.erroPainel.set(erroAo(e, 'registrar a chegada'))
    });
  }
  ehHoje(inicio: string) { return inicio.slice(0, 10) === hojeLocal(); }
  indicarRetorno(dias: number) {
    const p = this.painel();
    if (p?.tipo !== 'consulta' || !dias) return;
    this.consultas_.indicarRetorno(p.d.consulta.id, Number(dias)).subscribe({
      next: c => { this.toast.sucesso(`Retorno até ${br(c.retornoAte!)}.`); this.abrirConsulta(c); },
      error: e => this.erroPainel.set(erroAo(e, 'indicar o retorno'))
    });
  }
  marcarRetorno() {
    const p = this.painel();
    if (p?.tipo !== 'consulta') return;
    const c = p.d.consulta;
    const prof = this.profissionais().find(x => x.id === c.profissionalId);
    const data = c.retornoAte ?? c.inicio.slice(0, 10);
    this.abrirMarcacao({ chave: `${c.profissionalId}|${data}`, titulo: c.profissionalNome, subtitulo: '', data, profissionalId: c.profissionalId, cor: prof?.cor ?? c.profissionalCor }, '08:00', c);
  }
  pedirConfirmacao(qual: 'faltou' | 'cancelar' | 'encerrar' | 'recusar') {
    this.confirmando.set(qual);
    // Encerrar e recusar: o foco vai para o botão seguro (Voltar), como no padrão de confirmação.
    const foco = { faltou: 'conf-faltou', cancelar: 'cmot', encerrar: 'conf-encerrar-voltar', recusar: 'conf-recusar-voltar' }[qual];
    setTimeout(() => document.getElementById(foco)?.focus());
  }
  voltarDaConfirmacao() {
    const qual = this.confirmando();
    this.confirmando.set(null);
    const origem = { faltou: 'acao-faltou', cancelar: 'acao-cancelar', encerrar: 'acao-encerrar', recusar: 'acao-recusar' }[qual ?? 'cancelar'];
    setTimeout(() => document.getElementById(origem)?.focus());
  }
  /** Ações da sala de espera direto do painel: chamar, desfazer a chegada, encerrar. */
  agirNaConsulta(qual: 'chamar' | 'desfazer' | 'encerrar') {
    const p = this.painel();
    if (p?.tipo !== 'consulta') return;
    const id = p.d.consulta.id, nome = p.d.consulta.pacienteNome;
    const opcoes: Record<typeof qual, [Observable<Consulta>, string, string]> = {
      chamar: [this.consultas_.chamar(id), `Chamando ${nome}.`, 'chamar o paciente'],
      desfazer: [this.consultas_.desfazerCheckIn(id), 'Chegada desfeita.', 'desfazer a chegada'],
      encerrar: [this.consultas_.finalizar(id), 'Atendimento encerrado.', 'encerrar o atendimento']
    };
    const [pedido, ok, acao] = opcoes[qual];
    pedido.subscribe({
      next: c => { this.toast.sucesso(ok); this.abrirConsulta(c); this.carregar(true); },
      error: e => this.erroPainel.set(erroAo(e, acao))
    });
  }
  /** Faltou ou cancelou: abre a marcação já com o paciente. */
  marcarDeNovo() {
    const p = this.painel();
    if (p?.tipo !== 'consulta') return;
    const c = p.d.consulta, hoje = this.hojeIso();
    const prof = this.profissionais().find(x => x.id === c.profissionalId);
    this.abrirMarcacao({ chave: `${c.profissionalId}|${hoje}`, titulo: c.profissionalNome, subtitulo: '', data: hoje, profissionalId: c.profissionalId,
      cor: prof?.cor ?? c.profissionalCor }, '', undefined,
      { id: c.pacienteId, nome: c.pacienteNome, telefone: c.pacienteTelefone, dataNascimento: null, ativo: true });
  }
  /** "Remarcar": os próximos livres do mesmo profissional, clicáveis, a partir de hoje. */
  abrirRemarcacao() {
    const p = this.painel();
    if (p?.tipo !== 'consulta') return;
    const c = p.d.consulta, hoje = this.hojeIso(), agora = deMin(this.agora());
    this.remarcandoLivres.set(null);
    this.remarcarLivresFalhou.set('');
    this.grade.horarios(c.profissionalId, hoje, c.tipoConsultaId, somarDias(hoje, DIAS_DE_PROCURA - 1)).subscribe({
      next: o => {
        const lista: LivreDaMarcacao[] = [];
        for (const d of o.dias) for (const h of d.horarios) {
          if (d.data === hoje && h.inicio < agora) continue;
          if (lista.length < LIVRES_NA_MARCACAO) lista.push({ data: d.data, inicio: h.inicio, fim: h.fim });
        }
        this.remarcandoLivres.set(lista);
      },
      error: e => { this.remarcarLivresFalhou.set(erroAo(e, 'buscar os horários livres')); this.remarcandoLivres.set([]); }
    });
  }
  /** Frase da falha ao buscar os livres da remarcação ('' = não falhou). */
  remarcarLivresFalhou = signal('');
  /** Remarcar pelo painel (sem arrastar): escolhe dia e hora. */
  remarcarPeloPainel(data: string, hora: string) {
    const p = this.painel();
    if (p?.tipo !== 'consulta' || !data || !hora) return;
    const c = p.d.consulta;
    this.painel.set({ tipo: 'remarcar', r: {
      consulta: c, hora, motivo: '',
      coluna: { chave: `${c.profissionalId}|${data}`, titulo: c.profissionalNome, subtitulo: '', data, profissionalId: c.profissionalId, cor: c.profissionalCor }
    } });
  }

  // ==================================================================== arrastar para remarcar
  podeArrastar(c: Consulta) { return this.podeAgendar() && (c.estado === 'agendada' || c.estado === 'confirmada'); }
  comecarArraste(ev: DragEvent, c: Consulta) {
    if (!this.podeArrastar(c)) { ev.preventDefault(); return; }
    this.arrastando.set(c);
    ev.dataTransfer?.setData('text/plain', String(c.id));
    if (ev.dataTransfer) ev.dataTransfer.effectAllowed = 'move';
  }
  sobre(ev: DragEvent, col: Coluna) {
    if (!this.arrastando()) return;
    ev.preventDefault();
    this.alvoArraste.set({ chave: col.chave, minutos: this.minutosDoEvento(ev) });
  }
  soltar(ev: DragEvent, col: Coluna) {
    const c = this.arrastando();
    ev.preventDefault();
    this.arrastando.set(null); this.alvoArraste.set(null);
    if (!c) return;
    const hora = deMin(this.minutosDoEvento(ev));
    if (col.data === c.inicio.slice(0, 10) && hora === c.inicio.slice(11, 16) && col.profissionalId === c.profissionalId) return;
    this.conflitos.set([]); this.erroPainel.set('');
    this.painel.set({ tipo: 'remarcar', r: { consulta: c, coluna: col, hora, motivo: '' } });
  }
  fimArraste() { this.arrastando.set(null); this.alvoArraste.set(null); }
  private minutosDoEvento(ev: DragEvent) {
    const alvo = (ev.currentTarget as HTMLElement).getBoundingClientRect();
    const y = ev.clientY - alvo.top;
    return this.faixa().ini + Math.max(0, Math.floor(y / PX_POR_MIN / PASSO) * PASSO);
  }

  confirmarRemarcacao(forcar = false) {
    const p = this.painel();
    if (p?.tipo !== 'remarcar') return;
    const r = p.r;
    const outroProf = r.coluna.profissionalId !== r.consulta.profissionalId;
    this.enviar(this.consultas_.remarcar(r.consulta.id, {
      inicio: `${r.coluna.data}T${r.hora}`, profissionalId: outroProf ? r.coluna.profissionalId : null,
      tipoConsultaId: outroProf ? null : r.consulta.tipoConsultaId, motivo: r.motivo.trim() || null, forcarEncaixe: forcar
    }), c => `Remarcada para ${this.brHora(c.inicio)}${c.encaixe ? ' (encaixe)' : ''}.`, 'remarcar a consulta');
  }
  campoRemarcacao(motivo: string) {
    const p = this.painel();
    if (p?.tipo === 'remarcar') this.painel.set({ tipo: 'remarcar', r: { ...p.r, motivo } });
  }

  // ==================================================================== envio comum
  private enviar(pedido: ReturnType<ConsultasServico['marcar']>, sucesso: (c: Consulta) => string, acao: string) {
    this.enviando.set(true); this.conflitos.set([]); this.erroPainel.set('');
    pedido.subscribe({
      next: c => { this.enviando.set(false); this.toast.sucesso(sucesso(c)); this.painel.set(null); this.carregar(true); },
      error: e => {
        this.enviando.set(false);
        this.erroPainel.set(erroAo(e, acao));
        const conflitos = (e as { error?: { conflitos?: ConflitoDeAgenda[] } })?.error?.conflitos;
        this.conflitos.set(Array.isArray(conflitos) ? conflitos : []);
      }
    });
  }
  /** "Forçar encaixe" só faz sentido quando o motivo é agenda (não passado) e a pessoa tem o gesto. */
  ofereceEncaixe = computed(() => this.podeEncaixe() && this.conflitos().length > 0 && !this.conflitos().some(c => c.motivo === 'passado'));
  /** Fechar pelo ×, Escape ou Cancelar: com a marcação já preenchida, pergunta antes de descartar
   *  (o padrão de "Descartar as alterações?" do produto, foco no Continuar editando). */
  /** Paciente que já veio na marcação (retorno, marcar de novo): não conta como "preenchido". */
  private pacienteAoAbrir: number | null = null;
  async fecharPeloUsuario() {
    const p = this.painel();
    if (p?.tipo === 'marcar') {
      const m = p.m;
      const preenchida = !!((m.paciente && m.paciente.id !== this.pacienteAoAbrir) || m.busca.trim() || m.novoNome.trim() || m.novoTelefone.trim() || m.observacao.trim());
      if (preenchida && !await this.dialogo.confirmar({ ...PERGUNTA_DESCARTAR, titulo: 'Descartar esta marcação?',
        texto: 'O que você preencheu nesta marcação ainda não foi salvo e será perdido.' })) return;
    }
    this.fechar();
  }
  fechar() { this.vagaLivre.set(null); this.fichaDe.set(null); this.painel.set(null); this.conflitos.set([]); this.erroPainel.set(''); this.errosMarcacao.set({}); }
}

// ==================================================================== datas em texto (hora local da clínica)
function fecharGrupo(grupo: Bloco[]) {
  const n = grupo.reduce((m, b) => Math.max(m, b.faixa + 1), 1);
  for (const b of grupo) b.faixas = n;
}
function ocupa(estado: string) { return estado !== 'cancelada' && estado !== 'remarcada'; }
export function paraMin(h: string) { const [a, b] = h.split(':').map(Number); return a * 60 + (b || 0); }
export function deMin(m: number) { return `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`; }
function minutoAgora() { const d = new Date(); return d.getHours() * 60 + d.getMinutes(); }
function hojeLocal() { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; }
export function somarDias(d: string, n: number) {
  const x = new Date(d + 'T12:00:00Z'); x.setUTCDate(x.getUTCDate() + n); return x.toISOString().slice(0, 10);
}
function diaDaSemana(d: string) { return new Date(d + 'T12:00:00Z').getUTCDay(); }
/** A semana começa na segunda. */
export function inicioDaSemana(d: string) { const w = diaDaSemana(d); return somarDias(d, w === 0 ? -6 : 1 - w); }
function br(d: string) { return `${d.slice(8, 10)}/${d.slice(5, 7)}/${d.slice(0, 4)}`; }
