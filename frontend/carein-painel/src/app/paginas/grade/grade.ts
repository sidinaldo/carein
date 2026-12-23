import { Component, OnDestroy, OnInit, computed, effect, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CampoData, CampoHora } from '../../nucleo/ui/campos-data-hora';
import { KeyValuePipe } from '@angular/common';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { DIAS_SEMANA, GradeServico, RECORRENCIAS, TIPOS_BLOQUEIO } from '../../nucleo/servicos/grade.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Bloqueio, ConsultaAfetada, DisponibilidadeDoDia, ExcecaoGrade, Feriado, Horario, NovoBloqueio, OfertaDeHorarios, Profissional, QuemAtendeHoje, TipoConsulta, TurnoSemanal } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { AcoesFormulario, ComAlteracoes, PERGUNTA_DESCARTAR, horaAgora, mudou } from '../../nucleo/ui/formulario';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { DialogoServico } from '../../nucleo/ui/dialogo';

type Aba = 'semana' | 'excecoes' | 'bloqueios' | 'feriados';
/** Um turno na edição: especialidade nula = todas; sala vazia = a do profissional. */
interface TurnoEditavel { inicio: string; fim: string; especialidadeId: number | null; sala: string; }

/** GRADE E BLOQUEIOS (Fase 2, bloco 3). A semana se edita inteira e se salva de uma vez; a exceção
 *  vale para um dia só, sem tocar na semana. Toda validação (sobreposição, 5 em 5 minutos, fuso) é do
 *  servidor; a tela mostra a frase dele. */
@Component({
  selector: 'app-grade',
  imports: [FormsModule, KeyValuePipe, RouterLink, CampoData, CampoHora, AcoesFormulario, TrazerParaVista, VALIDACAO],
  templateUrl: './grade.html',
  styleUrl: './grade.css'
})
export class GradePagina implements OnInit, OnDestroy, ComAlteracoes {
  private servico = inject(GradeServico);
  private cadastros = inject(CadastrosServico);
  private toast = inject(ToastServico);
  private rota = inject(ActivatedRoute);
  private dialogo = inject(DialogoServico);

  readonly dias = DIAS_SEMANA;
  readonly tipos = TIPOS_BLOQUEIO;
  readonly recorrencias = RECORRENCIAS;

  aba = signal<Aba>('semana');
  profissionais = signal<Profissional[]>([]);
  profissionalId = signal<number | null>(null);
  /** Falha ao carregar os profissionais (ex.: limite de requisições): erro com "Tentar de novo", nunca o vazio. */
  erroProfissionais = signal('');
  carregouProfissionais = signal(false);
  salvando = signal(false);
  /** Consultas que a última mudança deixou fora do horário. Só aviso: nada foi cancelado. */
  afetadas = signal<ConsultaAfetada[]>([]);

  /** Turnos por dia da semana (0 = domingo). */
  semana = signal<TurnoEditavel[][]>([[], [], [], [], [], [], []]);
  /** A semana como está no servidor: o que difere dela está "não salvo". */
  semanaSalva = signal<TurnoEditavel[][] | null>(null);
  salvoEm = signal<string | null>(null);
  sujoSemana = computed(() => mudou(this.semana(), this.semanaSalva()));
  /** Por dia: algo mudou desde o último salvar? */
  diaMudou = computed(() => this.semana().map((d, i) => mudou(d, this.semanaSalva()?.[i] ?? [])));
  /** Copiar um dia para outros: o dia de origem e os dias marcados. */
  copiandoDia = signal<number | null>(null);
  diasDestino = signal<number[]>([]);
  /** Copiar a semana de outro profissional. */
  copiarDeId = signal<number | null>(null);
  outrosProfissionais = computed(() => this.profissionais().filter(p => p.id !== this.profissionalId()));
  /** Especialidades e sala do profissional escolhido (o turno só aceita as dele). */
  especialidadesDoProf = computed(() => this.profissionais().find(p => p.id === this.profissionalId())?.especialidades ?? []);
  salaDoProf = computed(() => this.profissionais().find(p => p.id === this.profissionalId())?.sala ?? null);
  diaTeste = signal('');
  teste = signal<DisponibilidadeDoDia | null>(null);
  oferta = signal<OfertaDeHorarios | null>(null);
  tipos_ = signal<TipoConsulta[]>([]);
  tipoTeste = signal<number | null>(null);

  excecoes = signal<ExcecaoGrade[]>([]);
  excData = signal('');
  excMotivo = signal('');
  excTurnos = signal<Horario[]>([]);

  bloqueios = signal<Bloqueio[]>([]);
  novoBloq = signal<NovoBloqueio>(this.bloqueioVazio());

  ano = signal(new Date().getFullYear());
  /** Remover exceção, bloqueio ou feriado pede confirmação na linha (x/b/f + chave). */
  confirmando = signal<string | null>(null);
  feriados = signal<Feriado[]>([]);
  ferData = signal('');
  ferNome = signal('');

  // ==================================================================== quem atende hoje / conflito ao editar
  quemHoje = signal<QuemAtendeHoje | null>(null);
  /** Enquanto edita: o que o servidor diz da semana como está na tela (sem gravar). */
  previa = signal<{ afetadas: ConsultaAfetada[]; erro: string } | null>(null);
  private esperaPrevia?: ReturnType<typeof setTimeout>;
  private versaoPrevia = 0;

  constructor() {
    effect(() => {
      const sujo = this.sujoSemana(), prof = this.profissionalId(), turnos = this.turnosParaEnviar();
      clearTimeout(this.esperaPrevia);
      const v = ++this.versaoPrevia;
      if (!sujo || prof === null) { this.previa.set(null); return; }
      this.esperaPrevia = setTimeout(() => this.servico.simularGrade(prof, turnos).subscribe({
        next: g => { if (v === this.versaoPrevia) this.previa.set({ afetadas: g.consultasAfetadas ?? [], erro: '' }); },
        error: e => { if (v === this.versaoPrevia) this.previa.set({ afetadas: [], erro: erroAo(e, 'conferir a grade') }); }
      }), 500);
    });
  }
  ngOnDestroy() { clearTimeout(this.esperaPrevia); }

  turnosParaEnviar(): TurnoSemanal[] {
    return this.semana().flatMap((d, dia) => d.map(t => ({
      diaSemana: dia, inicio: t.inicio, fim: t.fim, especialidadeId: t.especialidadeId, sala: t.sala.trim() || null
    })));
  }

  carregarHoje() {
    this.erroHoje.set('');
    this.servico.hoje().subscribe({ next: h => this.quemHoje.set(h), error: e => { this.quemHoje.set(null); this.erroHoje.set(erroAo(e, 'ver quem atende hoje')); } });
  }
  /** Falhas de carga das partes da tela: viram erro com "Tentar de novo", nunca a lista vazia. */
  erroHoje = signal('');
  erroTipos = signal('');
  erroExcecoes = signal('');
  erroBloqueios = signal('');
  erroFeriados = signal('');
  /** Enquanto a lista não chegou, a tela diz "Carregando…" em vez de "Nenhum…". */
  carregandoExcecoes = signal(false);
  carregandoBloqueios = signal(true);
  carregandoFeriados = signal(true);
  carregarTipos() {
    this.erroTipos.set('');
    this.cadastros.tipos(false).subscribe({ next: t => this.tipos_.set(t), error: e => this.erroTipos.set(erroAo(e, 'carregar os tipos de consulta')) });
  }
  turnosTexto(h: Horario[]) { return h.map(x => `${x.inicio}–${x.fim}`).join(' · '); }

  /** A frase junto do turno marcado como inválido (a mesma regra do servidor). */
  motivoTurnoInvalido(dia: number, i: number): string {
    const t = this.semana()[dia][i];
    if (!t.inicio || !t.fim) return 'Preencha o início e o fim do turno.';
    if (t.fim <= t.inicio) return 'O turno termina antes de começar.';
    return 'Este turno se sobrepõe a outro do mesmo dia.';
  }
  /** Por que a grade não pode ser salva como está: o primeiro turno com problema, ou a recusa do servidor. */
  impedimentoSemana = computed(() => {
    for (const [dia, turnos] of this.semana().entries())
      for (let i = 0; i < turnos.length; i++)
        if (this.turnoInvalido(dia, i)) return `Corrija ${this.dias[dia]}, turno ${i + 1}. ${this.motivoTurnoInvalido(dia, i)}`;
    return this.previa()?.erro ?? '';
  });
  /** O problema do turno da exceção ('' = certo); o servidor recusaria ao salvar. */
  erroTurnoExcecao(i: number): string {
    const d = this.excTurnos(), t = d[i];
    if (!t.inicio || !t.fim) return 'Preencha o início e o fim do turno.';
    if (t.fim <= t.inicio) return 'O turno termina antes de começar.';
    return d.some((o, j) => j !== i && o.inicio < t.fim && t.inicio < o.fim) ? 'Este turno se sobrepõe a outro do mesmo dia.' : '';
  }
  vExc = new Validacao<'data' | 'turnos'>(() => ({
    data: this.excData() ? '' : 'Escolha o dia da exceção.',
    turnos: this.excTurnos().some((_, i) => this.erroTurnoExcecao(i)) ? 'Corrija o turno marcado em vermelho.' : ''
  }));
  vBloq = new Validacao<'inicio' | 'fim' | 'ate'>(() => {
    const b = this.novoBloq();
    return {
      inicio: b.inicio ? '' : 'Escolha o dia em que o bloqueio começa.',
      fim: !b.fim ? 'Escolha o dia em que o bloqueio termina.' : b.inicio && b.fim <= b.inicio ? 'O bloqueio termina antes de começar. Mude o fim.' : '',
      ate: b.recorrencia !== 'nenhuma' && b.recorrenteAte && b.inicio && b.recorrenteAte < b.inicio.slice(0, 10) ? 'A repetição termina antes de o bloqueio começar.' : ''
    };
  });
  vFer = new Validacao<'data' | 'nome'>(() => ({
    data: this.ferData() ? '' : 'Escolha o dia do feriado.',
    nome: this.ferNome().trim() ? '' : 'Escreva o nome do feriado.'
  }));

  /** Marca no campo o turno que não fecha (fim antes do início) ou que encosta em outro do mesmo dia. */
  turnoInvalido(dia: number, i: number): boolean {
    const d = this.semana()[dia], t = d[i];
    if (!t.inicio || !t.fim || t.fim <= t.inicio) return true;
    return d.some((o, j) => j !== i && o.inicio < t.fim && t.inicio < o.fim);
  }

  ngOnInit() {
    this.carregarHoje();
    this.carregarProfissionais();
    this.carregarTipos();
    this.carregarBloqueios();
    this.carregarFeriados();
  }

  carregarProfissionais() {
    this.erroProfissionais.set('');
    this.cadastros.profissionais(false).subscribe({
      next: p => {
        this.profissionais.set(p); this.carregouProfissionais.set(true);
        // Veio de Cadastros › Ver grade: abre já no profissional pedido.
        const pedido = Number(this.rota.snapshot.queryParamMap.get('profissional'));
        if (p.length) this.escolher(p.some(x => x.id === pedido) ? pedido : p[0].id);
      },
      error: e => this.erroProfissionais.set(erroAo(e, 'carregar os profissionais'))
    });
  }

  temAlteracoes() { return this.sujoSemana(); }

  /** Trocar de profissional com a semana alterada pergunta antes (a troca descartaria). */
  async trocarProfissional(id: number) {
    if (this.sujoSemana() && !(await this.dialogo.confirmar(PERGUNTA_DESCARTAR))) {
      const atual = this.profissionalId();
      this.profissionalId.set(null); queueMicrotask(() => this.profissionalId.set(atual));
      return;
    }
    this.salvoEm.set(null);
    this.escolher(id);
  }

  escolher(id: number) {
    this.profissionalId.set(Number(id));
    this.copiandoDia.set(null);
    this.copiarDeId.set(null);
    this.teste.set(null);
    this.oferta.set(null);
    this.servico.grade(Number(id)).subscribe({
      next: g => {
        const s: TurnoEditavel[][] = [[], [], [], [], [], [], []];
        for (const t of g.turnos) s[t.diaSemana].push({ inicio: t.inicio, fim: t.fim, especialidadeId: t.especialidadeId ?? null, sala: t.sala ?? '' });
        this.semana.set(s);
        this.semanaSalva.set(s.map(d => d.map(t => ({ ...t }))));
      },
      error: e => this.toast.erro(erroAo(e, 'carregar a grade'))
    });
    this.carregarExcecoes();
  }

  // ==================================================================== semana
  adicionarTurno(dia: number) {
    const s = this.semana().map(d => [...d]);
    const ultimo = s[dia][s[dia].length - 1];
    s[dia].push(ultimo ? { inicio: ultimo.fim, fim: ultimo.fim, especialidadeId: null, sala: '' } : { inicio: '08:00', fim: '12:00', especialidadeId: null, sala: '' });
    this.semana.set(s);
  }
  removerTurno(dia: number, i: number) {
    const s = this.semana().map(d => [...d]);
    s[dia].splice(i, 1);
    this.semana.set(s);
  }
  mudarTurno<K extends keyof TurnoEditavel>(dia: number, i: number, campo: K, valor: TurnoEditavel[K]) {
    const s = this.semana().map(d => d.map(t => ({ ...t })));
    s[dia][i][campo] = valor;
    this.semana.set(s);
  }
  salvarSemana() {
    const prof = this.profissionalId();
    if (prof === null || this.salvando() || this.impedimentoSemana()) return;
    const turnos = this.turnosParaEnviar();
    this.salvando.set(true);
    this.servico.salvarGrade(prof, turnos).subscribe({
      next: g => { this.toast.sucesso('Grade salva.'); this.avisar(g.consultasAfetadas); this.salvando.set(false); this.salvoEm.set(horaAgora()); this.escolher(prof); this.carregarHoje(); },
      error: e => { this.toast.erro(erroAo(e, 'salvar a grade')); this.salvando.set(false); }
    });
  }
  /** O turno mudou (ou é novo) desde o último salvar? */
  turnoMudou(dia: number, i: number): boolean {
    const antes = this.semanaSalva()?.[dia]?.[i];
    return !antes || mudou(this.semana()[dia][i], antes);
  }

  async descartarSemana() {
    if (!(await this.dialogo.confirmar(PERGUNTA_DESCARTAR))) return;
    const s = this.semanaSalva();
    if (s) this.semana.set(s.map(d => d.map(t => ({ ...t }))));
  }

  // ---- copiar um dia para outros dias (só na tela: vale depois de "Salvar grade")
  abrirCopia(dia: number) {
    this.copiandoDia.set(dia);
    // Sugestão: os outros dias úteis.
    this.diasDestino.set([1, 2, 3, 4, 5].filter(d => d !== dia));
  }
  alternarDestino(dia: number) {
    const atual = this.diasDestino();
    this.diasDestino.set(atual.includes(dia) ? atual.filter(d => d !== dia) : [...atual, dia].sort());
  }
  marcarDestinos(qual: 'uteis' | 'todos' | 'nenhum') {
    const origem = this.copiandoDia();
    const base = qual === 'uteis' ? [1, 2, 3, 4, 5] : qual === 'todos' ? [0, 1, 2, 3, 4, 5, 6] : [];
    this.diasDestino.set(base.filter(d => d !== origem));
  }
  aplicarCopia() {
    const origem = this.copiandoDia();
    if (origem === null || !this.diasDestino().length) return;
    const modelo = this.semana()[origem];
    this.semana.set(this.semana().map((d, i) => this.diasDestino().includes(i) ? modelo.map(t => ({ ...t })) : d));
    const n = this.diasDestino().length;
    this.toast.sucesso(`Turnos de ${this.dias[origem]} copiados para ${n === 1 ? '1 dia' : n + ' dias'}. Confira e salve a grade.`);
    this.copiandoDia.set(null);
  }

  /** Traz a semana de outro profissional para a tela (a especialidade que este não tem vira "Todas"). */
  copiarSemanaDe() {
    const de = this.copiarDeId();
    if (de === null) return;
    const minhas = new Set(this.especialidadesDoProf().map(e => e.id));
    this.servico.grade(Number(de)).subscribe({
      next: g => {
        const s: TurnoEditavel[][] = [[], [], [], [], [], [], []];
        for (const t of g.turnos) s[t.diaSemana].push({
          inicio: t.inicio, fim: t.fim, sala: t.sala ?? '',
          especialidadeId: t.especialidadeId != null && minhas.has(t.especialidadeId) ? t.especialidadeId : null
        });
        this.semana.set(s);
        const nome = this.profissionais().find(p => p.id === Number(de))?.nome ?? 'o outro profissional';
        this.toast.sucesso(`Semana de ${nome} copiada. Confira e salve a grade.`);
        this.copiarDeId.set(null);
      },
      error: e => this.toast.erro(erroAo(e, 'copiar a grade'))
    });
  }

  verDia() {
    const prof = this.profissionalId();
    if (prof === null || !this.diaTeste()) return;
    this.servico.disponibilidade(prof, this.diaTeste()).subscribe({
      next: d => this.teste.set(d),
      error: e => this.toast.erro(erroAo(e, 'ver o dia'))
    });
    this.servico.horarios(prof, this.diaTeste(), this.tipoTeste()).subscribe({
      next: o => this.oferta.set(o),
      error: e => this.toast.erro(erroAo(e, 'calcular os horários'))
    });
  }

  // ==================================================================== exceções
  carregarExcecoes() {
    const prof = this.profissionalId();
    if (prof === null) return;
    this.erroExcecoes.set(''); this.carregandoExcecoes.set(true);
    this.servico.excecoes(prof).subscribe({
      next: x => { this.excecoes.set(x); this.carregandoExcecoes.set(false); },
      error: e => { this.erroExcecoes.set(erroAo(e, 'carregar as exceções')); this.carregandoExcecoes.set(false); }
    });
  }
  adicionarTurnoExcecao() { this.excTurnos.set([...this.excTurnos(), { inicio: '08:00', fim: '12:00' }]); }
  mudarTurnoExcecao(i: number, campo: 'inicio' | 'fim', valor: string) {
    this.excTurnos.set(this.excTurnos().map((t, j) => j === i ? { ...t, [campo]: valor } : t));
  }
  removerTurnoExcecao(i: number) { this.excTurnos.set(this.excTurnos().filter((_, j) => j !== i)); }
  /** Exceção sem turno fecha o dia do profissional: pergunta antes, na linha, com foco no Voltar. */
  confirmandoExcSemTurno = signal(false);
  nomeDoProf = computed(() => this.profissionais().find(p => p.id === this.profissionalId())?.nome ?? 'O profissional');
  pedirSalvarExcecao() {
    if (!this.vExc.conferir()) return;
    if (this.excTurnos().length) { this.salvarExcecao(); return; }
    this.confirmandoExcSemTurno.set(true);
    setTimeout(() => document.getElementById('exc-sem-turno-voltar')?.focus());
  }
  voltarExcSemTurno() { this.confirmandoExcSemTurno.set(false); }
  salvarExcecao() {
    this.confirmandoExcSemTurno.set(false);
    const prof = this.profissionalId();
    if (prof === null) return;
    this.servico.definirExcecao(prof, this.excData(), this.excMotivo() || null, this.excTurnos()).subscribe({
      next: x => {
        this.toast.sucesso('Exceção salva.');
        this.avisar(x.consultasAfetadas);
        this.excData.set(''); this.excMotivo.set(''); this.excTurnos.set([]); this.vExc.limpar();
        this.carregarExcecoes();
      },
      error: e => this.toast.erro(erroAo(e, 'salvar a exceção'))
    });
  }
  removerExcecao(x: ExcecaoGrade) {
    const prof = this.profissionalId();
    if (prof === null) return;
    this.servico.removerExcecao(prof, x.data).subscribe({
      next: () => this.carregarExcecoes(),
      error: e => this.toast.erro(erroAo(e, 'remover a exceção'))
    });
  }

  // ==================================================================== bloqueios
  private bloqueioVazio(): NovoBloqueio {
    return { profissionalId: null, tipo: 'ferias', inicio: '', fim: '', motivo: null, recorrencia: 'nenhuma', recorrenteAte: null };
  }
  campoBloq<K extends keyof NovoBloqueio>(campo: K, valor: NovoBloqueio[K]) { this.novoBloq.set({ ...this.novoBloq(), [campo]: valor }); }
  carregarBloqueios() {
    this.erroBloqueios.set(''); this.carregandoBloqueios.set(true);
    this.servico.bloqueios().subscribe({
      next: b => { this.bloqueios.set(b); this.carregandoBloqueios.set(false); },
      error: e => { this.erroBloqueios.set(erroAo(e, 'carregar os bloqueios')); this.carregandoBloqueios.set(false); }
    });
  }
  criarBloqueio() {
    if (!this.vBloq.conferir()) return;
    const b = this.novoBloq();
    const pedido: NovoBloqueio = {
      ...b, profissionalId: b.profissionalId === null ? null : Number(b.profissionalId),
      motivo: b.motivo || null, recorrenteAte: b.recorrencia === 'nenhuma' ? null : (b.recorrenteAte || null)
    };
    this.servico.criarBloqueio(pedido).subscribe({
      next: b => { this.toast.sucesso('Bloqueio criado.'); this.avisar(b.consultasAfetadas); this.novoBloq.set(this.bloqueioVazio()); this.vBloq.limpar(); this.carregarBloqueios(); },
      error: e => this.toast.erro(erroAo(e, 'criar o bloqueio'))
    });
  }
  removerBloqueio(b: Bloqueio) {
    this.servico.removerBloqueio(b.id).subscribe({
      next: () => this.carregarBloqueios(),
      error: e => this.toast.erro(erroAo(e, 'remover o bloqueio'))
    });
  }

  // ==================================================================== feriados
  carregarFeriados() {
    this.erroFeriados.set(''); this.carregandoFeriados.set(true);
    this.servico.feriados(this.ano()).subscribe({
      next: f => { this.feriados.set(f); this.carregandoFeriados.set(false); },
      error: e => { this.erroFeriados.set(erroAo(e, 'carregar os feriados')); this.carregandoFeriados.set(false); }
    });
  }
  mudarAno(delta: number) { this.ano.set(this.ano() + delta); this.carregarFeriados(); }
  importar() {
    this.servico.importarFeriados(this.ano()).subscribe({
      next: n => { this.toast.sucesso(n.length ? `${n.length} feriados importados.` : 'Nada novo para importar.'); this.avisar(n.flatMap(f => f.consultasAfetadas ?? [])); this.carregarFeriados(); },
      error: e => this.toast.erro(erroAo(e, 'importar os feriados'))
    });
  }
  criarFeriado() {
    if (!this.vFer.conferir()) return;
    this.servico.criarFeriado(this.ferData(), this.ferNome()).subscribe({
      next: f => { this.avisar(f.consultasAfetadas); this.ferData.set(''); this.ferNome.set(''); this.vFer.limpar(); this.carregarFeriados(); },
      error: e => this.toast.erro(erroAo(e, 'criar o feriado'))
    });
  }
  removerFeriado(f: Feriado) {
    this.servico.removerFeriado(f.id).subscribe({
      next: () => this.carregarFeriados(),
      error: e => this.toast.erro(erroAo(e, 'remover o feriado'))
    });
  }

  private avisar(lista: ConsultaAfetada[] | null | undefined) { this.afetadas.set(lista ?? []); }

  /** Bloqueio: o servidor recebe "AAAA-MM-DDTHH:mm"; na tela, dia e hora em campos pt-BR. */
  parte(valor: string, qual: 'data' | 'hora'): string | null {
    const [d, h] = (valor ?? '').split('T');
    return (qual === 'data' ? d : h) || null;
  }
  juntar(campo: 'inicio' | 'fim', qual: 'data' | 'hora', v: string | null) {
    const atual = this.novoBloq()[campo] ?? '';
    let d = this.parte(atual, 'data') ?? '', h = this.parte(atual, 'hora') ?? '';
    if (qual === 'data') d = v ?? ''; else h = v ?? '';
    if (d && !h) h = campo === 'inicio' ? '00:00' : '23:55';
    this.campoBloq(campo, d ? `${d}T${h}` : '');
  }

  // ==================================================================== exibição
  /** "2030-03-04" → "04/03/2030"; "2030-03-04T10:00" → "04/03/2030 10:00". */
  br(texto: string): string {
    const [d, h] = texto.split('T');
    const [a, m, dia] = d.split('-');
    return `${dia}/${m}/${a}${h ? ' ' + h : ''}`;
  }
  diaDaSemana(data: string): string {
    const [a, m, d] = data.split('-').map(Number);
    return this.dias[new Date(a, m - 1, d).getDay()];
  }
  faixas(h: Horario[]): string { return h.length ? h.map(t => `${t.inicio}–${t.fim}`).join(', ') : 'não atende'; }
}
