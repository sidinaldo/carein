import { ChangeDetectorRef, Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, Subscription, forkJoin, merge, of } from 'rxjs';
import { catchError, map } from 'rxjs/operators';
import { SalaDeEsperaServico } from '../../nucleo/servicos/sala-de-espera.servico';
import { ConsultasServico } from '../../nucleo/servicos/consultas.servico';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { horaAgora } from '../../nucleo/ui/formulario';
import { Consulta, LinkTv, ItemSalaDeEspera, ItemSalaDeEsperaEsquecido, Profissional, SalaDeEspera } from '../../nucleo/modelos';
import { TvServico } from '../../nucleo/servicos/tv.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { LinkTvCampo } from '../../nucleo/ui/link-tv';
import { erroAo } from '../../nucleo/erros';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural } from '../../nucleo/ui/texto';
import { FichaRapida } from '../../nucleo/ui/ficha-rapida';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { teclaDeAtalho, temJanelaAberta } from '../../nucleo/ui/atalhos';

export type ColunaSala = 'aChegar' | 'naSala' | 'emAtendimento';
/** Espera DEPOIS do horário a partir da qual a sala avisa (vermelho + ícone). */
const ESPERA_LONGA_MIN = 30;

/** Releitura periódica só para os minutos de espera andarem; mudança de verdade chega pelo SignalR. */
const RELER_MS = 60_000;

/** Quais esquecidos a pessoa já viu (por aparelho): a faixa volta a uma linha até aparecer outro. */
const CHAVE_ESQUECIDOS_VISTOS = 'carein.sala.esquecidosVistos';

/** ===================== A SALA DE ESPERA (Fase 4, bloco 1) =====================
 *  Hoje, em três colunas: a chegar, na sala, em atendimento. Check-in, chamar, encerrar e desfazer a
 *  chegada — cada botão aparece só quando o servidor diz que pode. Atraso e espera vêm prontos.
 *  Ao vivo: outra recepcionista registrou a chegada, ou o médico chamou da sala dele, a tela relê.
 *  ============================================================================== */
@Component({
  selector: 'app-sala-de-espera',
  host: { '(document:keydown)': 'atalho($event)' },
  imports: [FormsModule, RouterLink, Situacao, FichaRapida, LinkTvCampo, TrazerParaVista],
  templateUrl: './sala-de-espera.html',
  styleUrl: './sala-de-espera.css'
})
export class SalaDeEsperaPagina implements OnInit, OnDestroy {
  /** Ficha rápida aberta sobre a sala (sem sair da tela). */
  fichaDe = signal<number | null>(null);

  /**
   * Atalhos: C = Chegou e H = Chamar no cartão com foco (sem foco, o foco vai ao primeiro cartão
   * da coluna, e a próxima tecla age: nunca age sem a pessoa ver em quem); ↑/↓ andam entre os cartões.
   * Parados com janela aberta e com uma pergunta aberta no cartão (falta, encerrar): ali a tecla não responde por ela.
   */
  atalho(ev: KeyboardEvent) {
    const t = teclaDeAtalho(ev);
    if (!t || this.fichaDe() !== null || temJanelaAberta()) return;
    const cartao = (document.activeElement as HTMLElement | null)?.closest<HTMLElement>('li.cartao-sala') ?? null;
    if (t === 'ArrowDown' || t === 'ArrowUp') {
      const todos = [...document.querySelectorAll<HTMLElement>('li.cartao-sala')].filter(c => c.offsetParent !== null);
      if (!todos.length) return;
      ev.preventDefault();
      const i = cartao ? todos.indexOf(cartao) : -1;
      const prox = t === 'ArrowDown' ? todos[Math.min(i + 1, todos.length - 1)] : todos[Math.max(i - 1, 0)];
      this.focarCartao(prox);
      return;
    }
    const coluna = t === 'c' ? 'aChegar' : t === 'h' ? 'naSala' : null;
    if (!coluna) return;
    ev.preventDefault();
    if (cartao?.querySelector('.confirmar')) return;
    if (cartao?.dataset['coluna'] === coluna) {
      const botao = cartao.querySelector<HTMLButtonElement>('.principal .btn');
      if (!botao) this.toast.info(coluna === 'aChegar' ? 'A chegada deste paciente não pode ser registrada por aqui.' : 'Este paciente não pode ser chamado por aqui.');
      else if (!botao.disabled) botao.click();
      else if (botao.title.startsWith('Encerre')) this.toast.info(botao.title + '.');
      return;
    }
    const primeiro = document.querySelector<HTMLElement>(`li.cartao-sala[data-coluna="${coluna}"]`);
    if (!primeiro) {
      if (this.sala()) this.toast.info(coluna === 'aChegar' ? 'Ninguém a chegar agora.' : 'Ninguém na sala para chamar.');
      return;
    }
    // Na janela estreita só uma coluna aparece: a da tecla vem para a frente antes do foco, senão ele não pega.
    if (primeiro.offsetParent === null) { this.escolherAba(coluna); this.cdr.detectChanges(); }
    this.focarCartao(primeiro);
  }
  /** O cartão escolhido fica inteiro à vista, acima da barra de baixo do celular. */
  private focarCartao(cartao: HTMLElement) { cartao.focus({ preventScroll: true }); cartao.scrollIntoView({ block: 'nearest' }); }
  private cdr = inject(ChangeDetectorRef);
  private servico = inject(SalaDeEsperaServico);
  private consultas = inject(ConsultasServico);
  private cadastros = inject(CadastrosServico);
  private aoVivo = inject(AoVivoServico);
  private toast = inject(ToastServico);

  private tv = inject(TvServico);
  auth = inject(AuthServico);

  /** Endereços da TV: lidos só quando a pessoa abre o quadro (o token não fica na tela à toa). */
  tvAberta = signal(false);
  tvs = signal<LinkTv[] | null>(null);
  erroTv = signal('');
  alternarTv() {
    this.tvAberta.update(a => !a);
    this.tvs.set(null); this.erroTv.set('');
    if (this.tvAberta()) this.tv.links().subscribe({ next: l => this.tvs.set(l), error: e => this.erroTv.set(erroAo(e, 'carregar os painéis de TV')) });
  }
  fecharTv() { if (this.tvAberta()) this.alternarTv(); document.getElementById('botao-tv')?.focus(); }

  sala = signal<SalaDeEspera | null>(null);
  profissionais = signal<Profissional[]>([]);
  profissionalId = signal<number | null>(null);
  erro = signal('');
  /** Hora da última leitura que deu certo: com erro e dados na tela, diz de quando eles são. */
  atualizadaAs = signal('');
  ocupado = signal<number | null>(null);
  /** No celular uma coluna por vez; abre em "Na sala" quando tem gente lá. */
  aba = signal<ColunaSala>('aChegar');
  private abaEscolhida = false;
  readonly colunas: { chave: ColunaSala; nome: string; curto: string; estado: string }[] = [
    { chave: 'aChegar', nome: 'A chegar', curto: 'A chegar', estado: 'agendada' },
    { chave: 'naSala', nome: 'Na sala', curto: 'Na sala', estado: 'aguardando' },
    { chave: 'emAtendimento', nome: 'Em atendimento', curto: 'Atendendo', estado: 'em_atendimento' }
  ];
  /** Coluna vazia encolhe e dá espaço às outras (só com as três lado a lado). */
  gradeColunas = computed(() => {
    const s = this.sala();
    if (!s) return null;
    return this.colunas.map(c => s[c.chave].length ? 'minmax(0, 1fr)' : 'minmax(190px, .55fr)').join(' ');
  });
  /** Faixa dos esquecidos em uma linha depois de vista. */
  esquecidosCompactos = signal(false);
  private chaveEsquecidos = '';
  /** Cartão com a confirmação de falta aberta. */
  confirmandoFalta = signal<number | null>(null);
  nomeProfissional = computed(() => this.profissionais().find(p => p.id === this.profissionalId())?.nome ?? null);

  /** Leituras saem juntas (aviso ao vivo + a própria ação) e podem voltar fora de ordem: só vale a
   *  resposta mais nova que a já aplicada, senão uma leitura velha recoloca número que já mudou. */
  private pedida = 0;
  private aplicada = 0;
  aoVivoLigado = computed(() => this.aoVivo.conectado());

  private inscricao?: Subscription;
  private relogio?: ReturnType<typeof setInterval>;

  ngOnInit() {
    this.cadastros.profissionais(false).subscribe({ next: p => this.profissionais.set(p), error: () => { } });
    this.carregar();
    this.inscricao = merge(this.aoVivo.agenda$, this.aoVivo.reconectou$).subscribe(() => this.carregar());
    this.relogio = setInterval(() => this.carregar(), RELER_MS);
  }
  ngOnDestroy() { this.inscricao?.unsubscribe(); if (this.relogio) clearInterval(this.relogio); }

  carregar() {
    const n = ++this.pedida;
    this.servico.obter(this.profissionalId()).subscribe({
      next: s => {
        if (n < this.aplicada) return;
        this.aplicada = n;
        this.sala.set(s); this.erro.set(''); this.atualizadaAs.set(horaAgora());
        this.notarEsquecidos(s);
        if (!this.abaEscolhida) this.aba.set(s.naSala.length ? 'naSala' : s.aChegar.length || !s.emAtendimento.length ? 'aChegar' : 'emAtendimento');
      },
      error: e => { if (n >= this.aplicada) this.erro.set(erroAo(e, 'carregar a sala de espera')); }
    });
  }
  filtrar(id: number | null) { this.profissionalId.set(id); this.aplicada = this.pedida + 1; this.carregar(); }
  escolherAba(c: ColunaSala) { this.aba.set(c); this.abaEscolhida = true; }
  itens(s: SalaDeEspera, c: ColunaSala) { return s[c]; }
  esperaLonga(i: ItemSalaDeEspera) {
    return i.faltamMinutos == null && (i.alemDoHorarioMinutos ?? i.esperaMinutos ?? 0) >= ESPERA_LONGA_MIN;
  }
  /** Chegou cedo não é espera; depois do horário, conta do horário (o servidor já mandou pronto). */
  textoEspera(i: ItemSalaDeEspera) {
    if (i.faltamMinutos != null) return `Chegou cedo · horário em ${this.minutos(i.faltamMinutos)}`;
    if (i.alemDoHorarioMinutos != null) {
      // Chegou depois do horário: diz o atraso dele e a espera desde a chegada.
      if (i.chegouAtrasadoMinutos) {
        const atraso = `Chegou ${this.minutos(i.chegouAtrasadoMinutos)} atrasado`;
        return i.alemDoHorarioMinutos < 1 ? atraso : `Atrasou ${this.minutos(i.chegouAtrasadoMinutos)} · espera ${this.minutos(i.alemDoHorarioMinutos)}`;
      }
      return i.alemDoHorarioMinutos < 1 ? 'No horário' : `${this.minutos(i.alemDoHorarioMinutos)} após o horário`;
    }
    return `Esperando há ${this.minutos(i.esperaMinutos ?? 0)}`;
  }
  estadoEspera(i: ItemSalaDeEspera) { return i.faltamMinutos != null ? 'tom_info' : this.esperaLonga(i) ? 'espera_longa' : 'aguardando'; }

  /** Viu uma vez, a faixa volta compacta nas próximas leituras; esquecido novo a abre de novo. */
  private notarEsquecidos(s: SalaDeEspera) {
    const chave = (s.esquecidos ?? []).map(e => e.consultaId).sort((a, b) => a - b).join(',');
    if (chave === this.chaveEsquecidos) return;
    this.chaveEsquecidos = chave;
    if (!chave) { this.esquecidosCompactos.set(false); return; }
    let visto = false;
    try { visto = localStorage.getItem(CHAVE_ESQUECIDOS_VISTOS) === chave; localStorage.setItem(CHAVE_ESQUECIDOS_VISTOS, chave); } catch { }
    this.esquecidosCompactos.set(visto);
  }
  totalEsquecidos(s: SalaDeEspera) { return Math.max(s.totalEsquecidos ?? 0, s.esquecidos?.length ?? 0); }
  /** De que dias são: "de 20/12", "de 20/12 e 21/12", "de 05/12 a 21/12". Com a lista cortada, as datas
   *  mais antigas não vieram: não diz. */
  diasEsquecidos(s: SalaDeEspera) {
    const lista = s.esquecidos ?? [];
    if (this.totalEsquecidos(s) > lista.length) return '';
    const dias = [...new Set(lista.map(e => e.data))].sort().map(d => this.dataBr(d).slice(0, 5));
    if (dias.length <= 2) return `de ${dias.join(' e ')}`;
    return `de ${dias[0]} a ${dias[dias.length - 1]}`;
  }
  compactarEsquecidos() { this.esquecidosCompactos.set(true); }

  podeEncerrarEChamar(i: ItemSalaDeEspera) { return !!i.encerraAntes && (i.podeChamar || !!i.chamadaTravada); }
  temRapidas(c: ColunaSala, i: ItemSalaDeEspera) {
    return !!(i.podeVerFicha || i.conversaId || (c === 'aChegar' && i.podeMarcarFalta)
      || (c === 'naSala' && (i.podeDesfazerCheckIn || this.podeEncerrarEChamar(i))));
  }
  pedirFalta(i: ItemSalaDeEspera) { this.confirmandoFalta.set(i.consultaId); setTimeout(() => document.getElementById('falta-sim-' + i.consultaId)?.focus()); }
  cancelarFalta(i: ItemSalaDeEspera) { this.confirmandoFalta.set(null); setTimeout(() => document.getElementById('falta-' + i.consultaId)?.focus()); }
  marcarFalta(i: ItemSalaDeEspera) {
    this.confirmandoFalta.set(null);
    this.agir(i, this.consultas.mudarEstado(i.consultaId, 'faltou', null), `Falta de ${i.paciente} registrada.`, 'registrar a falta');
  }

  checkIn(i: ItemSalaDeEspera) { this.agir(i, this.consultas.checkIn(i.consultaId), `${i.paciente} chegou.`, 'registrar a chegada'); }
  desfazer(i: ItemSalaDeEspera) { this.agir(i, this.consultas.desfazerCheckIn(i.consultaId), 'Chegada desfeita.', 'desfazer a chegada'); }
  chamar(i: ItemSalaDeEspera) { this.agir(i, this.consultas.chamar(i.consultaId), `Chamando ${i.paciente}.`, 'chamar o paciente'); }
  encerrarEChamar(i: ItemSalaDeEspera) {
    this.agir(i, this.consultas.encerrarEChamar(i.consultaId), `Atendimento de ${i.encerraAntes} encerrado. Chamando ${i.paciente}.`, 'encerrar e chamar');
  }
  finalizarEsquecido(e: ItemSalaDeEsperaEsquecido) {
    this.agir({ consultaId: e.consultaId } as ItemSalaDeEspera, this.consultas.finalizar(e.consultaId), `Atendimento de ${e.paciente} encerrado.`, 'encerrar o atendimento');
  }
  /** "Encerrar todos" os esquecidos que a pessoa pode encerrar: cada um pela rota de sempre (o servidor
   *  confere um a um); o que falhar fica na faixa e o aviso diz quantos. */
  confirmandoEncerrarTodos = signal(false);
  encerrandoTodos = signal(false);
  esquecidosEncerraveis(s: SalaDeEspera) { return (s.esquecidos ?? []).filter(e => e.podeFinalizar); }
  pedirEncerrarTodos() { this.confirmandoEncerrarTodos.set(true); setTimeout(() => document.getElementById('encerrar-todos-sim')?.focus()); }
  voltarEncerrarTodos() { this.confirmandoEncerrarTodos.set(false); setTimeout(() => document.getElementById('encerrar-todos')?.focus()); }
  encerrarTodos(s: SalaDeEspera) {
    const lista = this.esquecidosEncerraveis(s);
    if (!lista.length) return;
    this.encerrandoTodos.set(true);
    forkJoin(lista.map(e => this.consultas.finalizar(e.consultaId).pipe(map(() => true), catchError(() => of(false))))).subscribe(r => {
      const ok = r.filter(x => x).length, falhou = r.length - ok;
      this.encerrandoTodos.set(false); this.confirmandoEncerrarTodos.set(false);
      if (falhou) this.toast.erro(`${plural(ok, 'atendimento encerrado', 'atendimentos encerrados')}; ${plural(falhou, 'não encerrou', 'não encerraram')}. Tente de novo.`);
      else this.toast.sucesso(`${plural(ok, 'atendimento encerrado', 'atendimentos encerrados')}.`);
      this.carregar();
    });
  }
  /** Encerrar quem está em atendimento pergunta antes na linha (atendida não volta); foco no Voltar. */
  confirmandoEncerrar = signal<number | null>(null);
  pedirEncerrar(i: ItemSalaDeEspera) { this.confirmandoEncerrar.set(i.consultaId); setTimeout(() => document.getElementById('encerrar-voltar-' + i.consultaId)?.focus()); }
  cancelarEncerrar(i: ItemSalaDeEspera) { this.confirmandoEncerrar.set(null); setTimeout(() => document.getElementById('encerrar-' + i.consultaId)?.focus()); }
  finalizar(i: ItemSalaDeEspera) {
    this.confirmandoEncerrar.set(null);
    this.agir(i, this.consultas.finalizar(i.consultaId), 'Atendimento encerrado.', 'encerrar o atendimento');
  }

  private agir(i: ItemSalaDeEspera, pedido: Observable<Consulta>, ok: string, acao: string) {
    this.ocupado.set(i.consultaId);
    pedido.subscribe({
      next: () => { this.ocupado.set(null); this.toast.sucesso(ok); this.carregar(); },
      error: e => { this.ocupado.set(null); this.toast.erro(erroAo(e, acao)); this.carregar(); }
    });
  }

  readonly plural = plural;
  minutos(n: number) { return n < 60 ? `${n} min` : `${Math.floor(n / 60)} h ${String(n % 60).padStart(2, '0')}`; }
  dataBr(iso: string) { const [a, m, d] = iso.split('-'); return `${d}/${m}/${a}`; }
}
