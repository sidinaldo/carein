import { Component, DestroyRef, Injector, OnInit, afterNextRender, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { ConferenciaDeAgenda, ConsultaConferida, ImportacaoDeAgendaFeita, LinhaAgenda, NomeSemPar, PedidoDeAgenda, SituacaoNaAgenda, TelaDeAgenda } from '../../nucleo/modelos';
import { AgendaImportadaServico } from '../../nucleo/servicos/agenda-importada.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { AcoesFormulario } from '../../nucleo/ui/formulario';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural, quandoBr } from '../../nucleo/ui/texto';
import { ConferirAgenda } from './conferir-agenda';

interface Linha extends LinhaAgenda { id: number; }
type Filtro = 'todas' | 'com_erro' | 'para_decidir' | 'nova' | 'ja_na_agenda';
type Texto = 'paciente' | 'telefone' | 'data' | 'hora' | 'duracao';
/** Um nome da planilha e o cadastro escolhido para ele. Fica na tela depois da escolha, para poder trocar. */
interface Par { texto: string; linhas: number; id: number | null; }

const POR_VEZ = 50;
const ESPERA = 450;
const semAcento = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/\s+/g, ' ').trim();

/** ===================== IMPORTAR A AGENDA JÁ MARCADA =====================
 *  A planilha vira uma lista de consultas conferida pelo servidor a cada mudança. Erro e conflito de horário
 *  seguram a importação até alguém corrigir, decidir ou tirar a linha. Depois de importar, os lembretes ficam
 *  parados até o dono conferir (`ConferirAgenda`).
 *  ======================================================================= */
@Component({
  selector: 'app-importar-agenda',
  imports: [FormsModule, RouterLink, AcoesFormulario, Situacao, ConferirAgenda],
  templateUrl: './importar-agenda.html',
  styleUrls: ['../importar-contatos/importar-contatos.css', './importar-agenda.css']
})
export class ImportarAgenda implements OnInit {
  private servico = inject(AgendaImportadaServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  private injector = inject(Injector);
  salvou = output<void>();

  tela = signal<TelaDeAgenda | null>(null);
  erroTela = signal('');
  linhas = signal<Linha[]>([]);
  ddd = signal('');
  fontes = signal<string[]>([]);
  ignoradas = signal<string[]>([]);
  profissionais = signal<Par[]>([]);
  tipos = signal<Par[]>([]);

  colando = signal(false);
  texto = signal('');
  lendo = signal(false);
  erroLeitura = signal('');

  regra = signal('');
  confirmo = signal(false);
  busca = signal('');
  filtro = signal<Filtro>('todas');
  mostrando = signal(POR_VEZ);
  editando = signal<number | null>(null);

  /** Sobe a cada mudança: a resposta só vale para a versão que ela conferiu. */
  private versao = signal(0);
  private conferencia = signal<{ versao: number; r: ConferenciaDeAgenda; porId: Map<number, ConsultaConferida> } | null>(null);
  erroConferencia = signal('');
  salvando = signal(false);
  desfazendo = signal<number | null>(null);
  /** A importação que acabou de entrar: a conferência dela recebe o foco. */
  recente = signal<number | null>(null);
  private proximoId = 1;
  private espera?: ReturnType<typeof setTimeout>;
  private conferindo?: Subscription;

  readonly campos: { campo: Texto; rotulo: string; tipo: string; exemplo: string }[] = [
    { campo: 'paciente', rotulo: 'Paciente', tipo: 'text', exemplo: '' },
    { campo: 'telefone', rotulo: 'Telefone', tipo: 'tel', exemplo: 'Ex.: (84) 98888-7777' },
    { campo: 'data', rotulo: 'Data', tipo: 'text', exemplo: 'Ex.: 15/01/2027' },
    { campo: 'hora', rotulo: 'Hora', tipo: 'text', exemplo: 'Ex.: 14:30' },
    { campo: 'duracao', rotulo: 'Duração em minutos', tipo: 'text', exemplo: 'Ex.: 30' }
  ];
  readonly filtros: { codigo: Filtro; nome: string }[] = [
    { codigo: 'todas', nome: 'Todas' }, { codigo: 'com_erro', nome: 'Para corrigir' }, { codigo: 'para_decidir', nome: 'Com conflito' },
    { codigo: 'nova', nome: 'Prontas' }, { codigo: 'ja_na_agenda', nome: 'Já na agenda' }
  ];
  readonly plural = plural;
  readonly quando = (iso: string) => quandoBr(iso);

  constructor() { inject(DestroyRef).onDestroy(() => { clearTimeout(this.espera); this.conferindo?.unsubscribe(); }); }
  ngOnInit() { this.carregar(true); }
  carregar(primeira = false) {
    this.erroTela.set('');
    this.servico.tela().subscribe({
      next: t => { this.tela.set(t); if (primeira && !this.ddd()) this.ddd.set(t.dddSugerido ?? ''); },
      error: e => this.erroTela.set(erroAo(e, 'abrir a importação'))
    });
  }
  temAlteracoes() { return this.linhas().length > 0; }
  paradas = computed(() => this.tela()?.importacoes.filter(i => i.situacao === 'aguardando') ?? []);

  // ---------------------------------------------------------------- o que o servidor respondeu
  emDia = computed(() => this.conferencia()?.versao === this.versao());
  resultado = computed(() => this.conferencia()?.r ?? null);
  conferida(l: Linha) { return this.conferencia()?.porId.get(l.id); }
  marcadas = computed(() => this.linhas().filter(l => l.incluir).length);
  contagem = computed(() => {
    const c: Record<Filtro, number> = { todas: this.linhas().length, com_erro: 0, para_decidir: 0, nova: 0, ja_na_agenda: 0 };
    for (const l of this.linhas()) { const s = this.conferida(l)?.situacao; if (s && s in c) c[s as Filtro]++; }
    return c;
  });
  filtradas = computed(() => {
    const f = this.filtro(), b = semAcento(this.busca());
    return this.linhas().filter(l => (f === 'todas' || this.conferida(l)?.situacao === f || l.id === this.editando())
      && (!b || [l.paciente, l.profissional, this.conferida(l)?.profissional, l.data].some(t => semAcento(t ?? '').includes(b))));
  });
  visiveis = computed(() => this.filtradas().slice(0, this.mostrando()));
  todasMarcadas = computed(() => this.filtradas().length > 0 && this.filtradas().every(l => l.incluir));
  algumasMarcadas = computed(() => !this.todasMarcadas() && this.filtradas().some(l => l.incluir));
  semDdd = computed(() => this.linhas().filter(l => this.conferida(l)?.erros.telefone?.startsWith('Falta o DDD')).length);
  erroDdd = computed(() => this.ddd().length === 1 ? 'O DDD tem 2 números.' : '');
  aceitas = computed(() => this.linhas().filter(l => l.incluir && l.aceitar && this.conferida(l)?.conflitos.length).length);

  impedimento = computed(() => {
    if (!this.linhas().length) return '';
    if (this.erroDdd()) return 'complete o DDD.';
    if (this.erroConferencia()) return 'a lista ainda não foi conferida.';
    const c = this.resultado();
    if (!this.emDia() || !c) return 'espere a conferência da lista.';
    if (!this.marcadas()) return 'marque ao menos uma consulta.';
    if (c.comErro) return `corrija ou desmarque ${plural(c.comErro, 'consulta', 'consultas')}.`;
    if (c.paraDecidir) return `decida ${plural(c.paraDecidir, 'conflito', 'conflitos')} de horário.`;
    if (!c.novas) return 'nenhuma consulta marcada é nova.';
    if (c.pacientesNovos && !this.regra()) return 'escolha se os pacientes novos podem receber lembrete.';
    return this.confirmo() ? '' : 'marque a confirmação.';
  });
  textoSalvar = computed(() => { const n = this.resultado()?.novas ?? 0; return n ? `Importar ${plural(n, 'consulta', 'consultas')}` : 'Importar'; });

  situacao(l: Linha): { estado: string; texto: string } {
    const c = this.conferida(l);
    if (!c) return { estado: 'tom_neutro', texto: 'Conferindo…' };
    const textos: Record<SituacaoNaAgenda, { estado: string; texto: string }> = {
      ja_na_agenda: { estado: 'tom_neutro', texto: 'Já na agenda' }, repetida: { estado: 'tom_neutro', texto: 'Repetida' }, passada: { estado: 'tom_neutro', texto: 'Já passou' },
      com_erro: { estado: 'tom_perigo', texto: 'Corrigir' }, para_decidir: { estado: 'tom_atencao', texto: 'Conflito de horário' },
      nova: c.conflitos.length ? { estado: 'tom_atencao', texto: 'Entra como encaixe' } : { estado: 'tom_ok', texto: 'Pronta' }
    };
    return !l.incluir && ['nova', 'com_erro', 'para_decidir'].includes(c.situacao) ? { estado: 'tom_neutro', texto: 'Não entra' } : textos[c.situacao];
  }
  /** O dia e a hora entendidos; sem isso, o que veio escrito. */
  quandoDe(l: Linha) { const i = this.conferida(l)?.inicio; return i ? quandoBr(i) : [l.data, l.hora].filter(Boolean).join(' às ') || 'Sem data'; }
  erros(l: Linha): string[] { return Object.values(this.conferida(l)?.erros ?? {}); }
  erro(l: Linha, campo: keyof LinhaAgenda) { return this.conferida(l)?.erros[campo] ?? ''; }

  // ---------------------------------------------------------------- montar a lista
  escolherArquivo(campo: HTMLInputElement) {
    const f = campo.files?.[0];
    campo.value = '';   // o mesmo arquivo, corrigido, pode ser escolhido de novo
    if (f) this.ler(f);
  }
  ler(origem: File | string) {
    if (this.lendo() || (typeof origem === 'string' && !origem.trim())) return;
    this.lendo.set(true); this.erroLeitura.set('');
    this.servico.ler(origem, this.erroDdd() ? '' : this.ddd()).subscribe({
      next: r => {
        this.lendo.set(false); this.colando.set(false); this.texto.set('');
        this.ignoradas.set(r.colunasIgnoradas);
        const fonte = typeof origem === 'string' ? 'Lista colada' : origem.name;
        this.fontes.update(f => f.includes(fonte) ? f : [...f, fonte]);
        this.filtro.set('todas'); this.busca.set(''); this.mostrando.set(POR_VEZ);
        this.juntarPares(r);
        this.mudarLista([...this.linhas(), ...r.linhas.map(c => ({ ...c.linha, id: this.proximoId++ }))]);
      },
      error: e => { this.lendo.set(false); this.erroLeitura.set(erroAo(e, 'ler a agenda')); }
    });
  }
  mudar(id: number, m: Partial<LinhaAgenda>) { this.mudarLista(this.linhas().map(l => l.id === id ? { ...l, ...m } : l)); }
  /** Mudar quem ou quando desfaz o "marcar assim mesmo": o conflito aceito era o do horário antigo. */
  escrever(id: number, campo: Texto, valor: string) { this.mudar(id, { [campo]: valor, aceitar: false, ...(campo === 'paciente' && { pacienteId: null }) }); }
  marcarFiltradas(incluir: boolean) { const ids = new Set(this.filtradas().map(l => l.id)); this.mudarLista(this.linhas().map(l => ids.has(l.id) ? { ...l, incluir } : l)); }
  private nas(s: SituacaoNaAgenda, m: Partial<LinhaAgenda>) {
    this.mudarLista(this.linhas().map(l => l.incluir && this.conferida(l)?.situacao === s ? { ...l, ...m } : l)); this.filtrar('todas');
  }
  desmarcarComErro() { this.nas('com_erro', { incluir: false }); }
  aceitarConflitos() { this.nas('para_decidir', { aceitar: true }); }
  deixarConflitosDeFora() { this.nas('para_decidir', { incluir: false }); }

  private juntarPares(r: ConferenciaDeAgenda) {
    const mais = (de: Par[], novos: NomeSemPar[]) => [...de.map(p => ({ ...p, linhas: novos.find(n => semAcento(n.texto) === semAcento(p.texto))?.linhas ?? p.linhas })),
      ...novos.filter(n => !de.some(p => semAcento(p.texto) === semAcento(n.texto))).map(n => ({ ...n, id: null }))];
    this.profissionais.update(p => mais(p, r.profissionaisSemPar)); this.tipos.update(t => mais(t, r.tiposSemPar));
  }
  /** Uma escolha vale para todas as linhas com o mesmo nome. */
  escolherPar(qual: 'profissional' | 'tipo', texto: string, id: number | null) {
    const pares = qual === 'profissional' ? this.profissionais : this.tipos, campo = qual === 'profissional' ? 'profissionalId' : 'tipoConsultaId';
    pares.update(l => l.map(p => p.texto === texto ? { ...p, id } : p));
    this.mudarLista(this.linhas().map(l => semAcento(l[qual] ?? '') === semAcento(texto) ? { ...l, [campo]: id, aceitar: false } : l));
  }
  editar(id: number) {
    const abrir = this.editando() !== id;
    this.editando.set(abrir ? id : null);
    afterNextRender(() => document.getElementById(abrir ? `ia-paciente-${id}` : `ia-editar-${id}`)?.focus(), { injector: this.injector });
  }
  filtrar(f: Filtro) { this.editando.set(null); this.filtro.set(f); this.mostrando.set(POR_VEZ); }
  procurar(t: string) { this.busca.set(t); this.mostrando.set(POR_VEZ); }
  mostrarMais() { this.mostrando.update(n => n + POR_VEZ); }
  mudarDdd(t: string) { this.ddd.set(t.replace(/\D/g, '').slice(0, 2)); this.agendar(); }
  private mudarLista(l: Linha[]) { this.linhas.set(l); this.agendar(); }

  baixarModelo() {
    const d = new Date(Date.now() + 7 * 864e5), dois = (n: number) => String(n).padStart(2, '0');
    const csv = `\uFEFFPaciente;Telefone;Data;Hora;Profissional;Tipo;Duração\r\nMaria Exemplo;(84) 98888-7777;${dois(d.getDate())}/${dois(d.getMonth() + 1)}/${d.getFullYear()};14:30;${this.tela()?.profissionais[0]?.nome ?? 'Dra. Ana'};;\r\n`;
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
    Object.assign(document.createElement('a'), { href: url, download: 'agenda.csv' }).click();
    setTimeout(() => URL.revokeObjectURL(url));
  }

  // ---------------------------------------------------------------- conferir e gravar
  private agendar() {
    clearTimeout(this.espera); this.conferindo?.unsubscribe();
    this.erroConferencia.set('');
    this.versao.update(v => v + 1);
    if (!this.linhas().length) { this.conferencia.set(null); return; }
    if (!this.erroDdd()) this.espera = setTimeout(() => this.conferir(), ESPERA);
  }
  conferir() {
    const de = this.linhas(), versao = this.versao();
    this.erroConferencia.set('');
    this.conferindo = this.servico.conferir(this.pedido()).subscribe({
      next: r => { this.juntarPares(r); this.conferencia.set({ versao, r, porId: new Map(de.map((l, i) => [l.id, r.linhas[i]])) }); },
      error: e => this.erroConferencia.set(erroAo(e, 'conferir a agenda'))
    });
  }
  private pedido(): PedidoDeAgenda {
    return { linhas: this.linhas().map(({ id, ...l }) => l), dddPadrao: this.ddd() || null, regra: this.regra() || null, confirmo: this.confirmo(), fonte: this.fontes().join(' + ') };
  }
  importar() {
    if (this.salvando() || this.impedimento()) return;
    this.salvando.set(true);
    this.servico.importar(this.pedido()).subscribe({
      next: r => {
        this.salvando.set(false); this.esvaziar(); this.recente.set(r.importacaoId);
        this.toast.sucesso(`${plural(r.consultas, 'consulta importada', 'consultas importadas')}. Nenhuma mensagem foi enviada.`);
        this.carregar(); this.salvou.emit();
      },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'importar')); this.conferir(); }
    });
  }
  async limpar() {
    if (await this.dialogo.confirmar({ titulo: 'Limpar a lista?', texto: 'As consultas desta lista ainda não foram importadas.', confirmar: 'Limpar', cancelar: 'Continuar', perigo: true })) this.esvaziar();
  }
  private esvaziar() {
    this.fontes.set([]); this.ignoradas.set([]); this.profissionais.set([]); this.tipos.set([]); this.editando.set(null); this.filtro.set('todas'); this.busca.set('');
    this.regra.set(''); this.confirmo.set(false);
    this.mudarLista([]);
  }
  mudou() { this.recente.set(null); this.carregar(); this.salvou.emit(); }

  // ---------------------------------------------------------------- desfazer
  desfazer(i: ImportacaoDeAgendaFeita) {
    if (this.desfazendo()) return;
    this.desfazendo.set(i.id);
    const falhou = (e: unknown) => { this.desfazendo.set(null); this.toast.erro(erroAo(e, 'desfazer a importação')); };
    this.servico.efeito(i.id).subscribe({
      next: async e => {
        if (!e.apagar) { this.desfazendo.set(null); this.toast.erro(`Não há o que desfazer: ${e.motivos.join('; ')}.`); return; }
        const pacientes = e.pacientesQueSaem ? ` ${plural(e.pacientesQueSaem, 'paciente que só existia', 'pacientes que só existiam')} por causa da importação também ${e.pacientesQueSaem === 1 ? 'sai' : 'saem'}.` : '';
        const ficam = e.manter ? ` ${plural(e.manter, 'fica', 'ficam')}: ${e.motivos.join('; ')}${i.situacao === 'aguardando' ? ', com lembrete normal' : ''}.` : '';
        const sim = await this.dialogo.confirmar({
          titulo: 'Desfazer esta importação?', texto: `${plural(e.apagar, 'consulta sai', 'consultas saem')} da agenda.${pacientes}${ficam} Nenhum paciente é avisado.`,
          confirmar: `Tirar ${plural(e.apagar, 'consulta', 'consultas')}`, cancelar: 'Manter', perigo: true
        });
        if (!sim) { this.desfazendo.set(null); return; }
        this.servico.desfazer(i.id).subscribe({
          next: r => {
            this.desfazendo.set(null);
            this.toast.sucesso(`Importação desfeita: ${plural(r.apagar, 'consulta saiu', 'consultas saíram')} da agenda.`);
            this.mudou();
            if (this.linhas().length) this.agendar();   // o que saiu volta a ser novo
          },
          error: falhou
        });
      },
      error: falhou
    });
  }
}
