import { Component, DestroyRef, Injector, OnInit, afterNextRender, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { ConferenciaDeContatos, ContatoConferido, ContatosImportados, ImportacaoFeita, LinhaContato, PedidoDeContatos, TelaDeContatos } from '../../nucleo/modelos';
import { ContatosServico } from '../../nucleo/servicos/contatos.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { AcoesFormulario } from '../../nucleo/ui/formulario';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural, quandoBr } from '../../nucleo/ui/texto';

interface Linha extends LinhaContato { id: number; }
type Filtro = 'todos' | 'com_erro' | 'novo' | 'ja_cadastrado';
/** A agenda do aparelho pelo navegador. Hoje só o Chrome do Android tem. */
interface AgendaDoAparelho { select(campos: string[], opcoes: { multiple: boolean }): Promise<{ name?: string[]; tel?: string[] }[]>; }

const POR_VEZ = 50;
/** Quanto esperar depois da última mudança para conferir. */
const ESPERA = 450;
const semAcento = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();

/** ===================== IMPORTAR CONTATOS =====================
 *  Planilha, lista colada ou agenda do celular caem na mesma lista, com uma caixa por contato. O servidor
 *  confere tudo a cada mudança e a tela só mostra o que ele respondeu. A origem, a regra de quem recebe
 *  lembrete e a confirmação são de quem importa: nada vem escolhido.
 *  ============================================================ */
@Component({
  selector: 'app-importar-contatos',
  imports: [FormsModule, RouterLink, AcoesFormulario, Situacao],
  templateUrl: './importar-contatos.html',
  styleUrl: './importar-contatos.css'
})
export class ImportarContatos implements OnInit {
  private servico = inject(ContatosServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  private injector = inject(Injector);
  salvou = output<void>();

  tela = signal<TelaDeContatos | null>(null);
  erroTela = signal('');
  linhas = signal<Linha[]>([]);
  ddd = signal('');
  fontes = signal<string[]>([]);
  ignoradas = signal<string[]>([]);
  daAgenda = signal(false);

  colando = signal(false);
  texto = signal('');
  lendo = signal(false);
  erroLeitura = signal('');

  origem = signal('');
  detalhe = signal('');
  regra = signal('');
  confirmo = signal(false);

  busca = signal('');
  filtro = signal<Filtro>('todos');
  mostrando = signal(POR_VEZ);
  editando = signal<number | null>(null);

  /** Sobe a cada mudança: a resposta só vale para a versão que ela conferiu. */
  private versao = signal(0);
  private conferencia = signal<{ versao: number; r: ConferenciaDeContatos; porId: Map<number, ContatoConferido> } | null>(null);
  erroConferencia = signal('');
  salvando = signal(false);
  gravado = signal<ContatosImportados | null>(null);
  desfazendo = signal<number | null>(null);
  private proximoId = 1;
  private espera?: ReturnType<typeof setTimeout>;
  private conferindo?: Subscription;

  readonly campos: { campo: 'nome' | 'telefone' | 'dataNascimento' | 'cpf' | 'email'; rotulo: string; tipo: string; exemplo: string }[] = [
    { campo: 'nome', rotulo: 'Nome', tipo: 'text', exemplo: '' },
    { campo: 'telefone', rotulo: 'Telefone', tipo: 'tel', exemplo: 'Ex.: (84) 98888-7777' },
    { campo: 'dataNascimento', rotulo: 'Nascimento', tipo: 'text', exemplo: 'Ex.: 31/12/1980' },
    { campo: 'cpf', rotulo: 'CPF', tipo: 'text', exemplo: '' },
    { campo: 'email', rotulo: 'E-mail', tipo: 'email', exemplo: '' }
  ];
  readonly plural = plural;
  readonly quando = quandoBr;
  readonly temAgenda = typeof navigator !== 'undefined' && 'contacts' in navigator && 'ContactsManager' in globalThis;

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

  // ---------------------------------------------------------------- o que o servidor respondeu
  emDia = computed(() => this.conferencia()?.versao === this.versao());
  resultado = computed(() => this.conferencia()?.r ?? null);
  conferida(l: Linha) { return this.conferencia()?.porId.get(l.id); }
  marcados = computed(() => this.linhas().filter(l => l.incluir).length);
  contagem = computed(() => {
    const c = { todos: this.linhas().length, com_erro: 0, novo: 0, ja_cadastrado: 0 };
    for (const l of this.linhas()) { const s = this.conferida(l)?.situacao; if (s && s !== 'repetido') c[s]++; }
    return c;
  });
  filtradas = computed(() => {
    const f = this.filtro(), b = semAcento(this.busca().trim()), digitos = b.replace(/\D/g, '');
    return this.linhas().filter(l => (f === 'todos' || this.conferida(l)?.situacao === f || l.id === this.editando())
      && (!b || semAcento(l.nome ?? '').includes(b) || (digitos.length > 2 && (l.telefone ?? '').replace(/\D/g, '').includes(digitos))));
  });
  visiveis = computed(() => this.filtradas().slice(0, this.mostrando()));
  todosMarcados = computed(() => this.filtradas().length > 0 && this.filtradas().every(l => l.incluir));
  algunsMarcados = computed(() => !this.todosMarcados() && this.filtradas().some(l => l.incluir));

  aceitaTodos = computed(() => this.tela()?.origens.find(o => o.codigo === this.origem())?.aceitaTodos ?? true);
  /** Quantos só têm esse problema de telefone: resolvem-se de uma vez no campo do DDD. */
  semDdd = computed(() => this.linhas().filter(l => this.conferida(l)?.erros.telefone?.startsWith('Falta o DDD')).length);
  erroDdd = computed(() => this.ddd().length === 1 ? 'O DDD tem 2 números.' : '');
  impedimento = computed(() => {
    if (!this.linhas().length) return '';
    if (this.erroDdd()) return 'complete o DDD.';
    if (this.erroConferencia()) return 'a lista ainda não foi conferida.';
    const c = this.resultado();
    if (!this.emDia() || !c) return 'espere a conferência da lista.';
    if (!this.marcados()) return 'marque ao menos um contato.';
    if (c.comErro) return `corrija ou desmarque ${plural(c.comErro, 'contato', 'contatos')}.`;
    if (!c.novos) return 'todos os marcados já são pacientes.';
    if (!this.origem()) return 'escolha de onde vêm os contatos.';
    if (this.origem() === 'outra' && !this.detalhe().trim()) return 'escreva de onde vêm os contatos.';
    if (!this.regra()) return 'escolha quem pode receber lembrete.';
    return this.confirmo() ? '' : 'marque a confirmação.';
  });
  textoSalvar = computed(() => { const n = this.resultado()?.novos ?? 0; return n ? `Importar ${plural(n, 'contato', 'contatos')}` : 'Importar'; });

  situacao(l: Linha): { estado: string; texto: string } {
    const c = this.conferida(l);
    if (!c) return { estado: 'tom_neutro', texto: 'Conferindo…' };
    switch (c.situacao) {
      case 'ja_cadastrado': return { estado: 'tom_neutro', texto: 'Já é paciente' };
      case 'repetido': return { estado: 'tom_neutro', texto: 'Repetido' };
      case 'com_erro': return { estado: 'tom_perigo', texto: 'Corrigir' };
      default: return l.incluir ? { estado: 'tom_ok', texto: 'Pronto' } : { estado: 'tom_neutro', texto: 'Não entra' };
    }
  }
  erros(l: Linha): string[] { return Object.values(this.conferida(l)?.erros ?? {}); }
  erro(l: Linha, campo: keyof LinhaContato) { return this.conferida(l)?.erros[campo] ?? ''; }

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
        this.juntar(r.linhas.map(c => c.linha), typeof origem === 'string' ? 'Lista colada' : origem.name);
      },
      error: e => { this.lendo.set(false); this.erroLeitura.set(erroAo(e, 'ler a lista')); }
    });
  }
  async abrirAgenda() {
    this.erroLeitura.set('');
    try {
      const agenda = (navigator as unknown as { contacts: AgendaDoAparelho }).contacts;
      const escolhidos = await agenda.select(['name', 'tel'], { multiple: true });
      if (!escolhidos.length) return;
      this.juntar(escolhidos.map(c => ({
        nome: c.name?.[0] ?? '', telefone: c.tel?.join(' / ') ?? '', dataNascimento: null, cpf: null, email: null, lembrete: null, incluir: true
      })), 'Agenda do celular');
    } catch { this.erroLeitura.set('A agenda do celular não abriu. Exporte os contatos em .vcf e use Enviar arquivo.'); }
  }
  private juntar(novas: LinhaContato[], fonte: string) {
    this.fontes.update(f => f.includes(fonte) ? f : [...f, fonte]);
    if (novas.some(l => !l.incluir)) this.daAgenda.set(true);
    this.filtro.set('todos'); this.busca.set(''); this.mostrando.set(POR_VEZ);
    this.mudarLista([...this.linhas(), ...novas.map(l => ({ ...l, id: this.proximoId++ }))]);
  }
  mudar(id: number, campo: keyof LinhaContato, valor: string) { this.mudarLista(this.linhas().map(l => l.id === id ? { ...l, [campo]: valor } : l)); }
  marcar(id: number, incluir: boolean) { this.mudarLista(this.linhas().map(l => l.id === id ? { ...l, incluir } : l)); }
  marcarFiltradas(incluir: boolean) {
    const ids = new Set(this.filtradas().map(l => l.id));
    this.mudarLista(this.linhas().map(l => ids.has(l.id) ? { ...l, incluir } : l));
  }
  desmarcarComErro() { this.mudarLista(this.linhas().map(l => this.conferida(l)?.situacao === 'com_erro' ? { ...l, incluir: false } : l)); this.filtrar('todos'); }
  editar(id: number) {
    const abrir = this.editando() !== id;
    this.editando.set(abrir ? id : null);
    afterNextRender(() => document.getElementById(abrir ? `ic-nome-${id}` : `ic-editar-${id}`)?.focus(), { injector: this.injector });
  }
  filtrar(f: Filtro) { this.editando.set(null); this.filtro.set(f); this.mostrando.set(POR_VEZ); }
  procurar(t: string) { this.busca.set(t); this.mostrando.set(POR_VEZ); }
  mostrarMais() { this.mostrando.update(n => n + POR_VEZ); }
  mudarDdd(t: string) { this.ddd.set(t.replace(/\D/g, '').slice(0, 2)); this.agendar(); }
  mudarOrigem(o: string) {
    this.origem.set(o);
    // "Todos" não vale para esta origem: a escolha volta a ser de quem importa.
    if (this.regra() === 'todos' && !this.aceitaTodos()) this.mudarRegra('');
  }
  mudarRegra(r: string) { this.regra.set(r); this.agendar(); }
  private mudarLista(l: Linha[]) { this.gravado.set(null); this.linhas.set(l); this.agendar(); }

  /** Um CSV que o Excel em português abre direto, com acento. */
  baixarModelo() {
    const csv = '\uFEFFNome;Telefone;Nascimento;CPF;E-mail;Lembrete\r\nMaria Exemplo;(84) 98888-7777;31/12/1980;;maria@exemplo.com;Sim\r\n';
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
    Object.assign(document.createElement('a'), { href: url, download: 'contatos.csv' }).click();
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
      next: r => this.conferencia.set({ versao, r, porId: new Map(de.map((l, i) => [l.id, r.linhas[i]])) }),
      error: e => this.erroConferencia.set(erroAo(e, 'conferir a lista'))
    });
  }
  private pedido(): PedidoDeContatos {
    return {
      linhas: this.linhas().map(({ id, ...l }) => l), dddPadrao: this.ddd() || null, origem: this.origem() || null,
      origemDetalhe: this.origem() === 'outra' ? this.detalhe().trim() : null, regra: this.regra() || null, confirmo: this.confirmo(),
      fonte: this.fontes().join(' + ')
    };
  }
  importar() {
    if (this.salvando() || this.impedimento()) return;
    this.salvando.set(true);
    this.servico.importar(this.pedido()).subscribe({
      next: r => {
        this.salvando.set(false); this.esvaziar(); this.gravado.set(r);
        this.toast.sucesso(`${plural(r.criados, 'paciente importado', 'pacientes importados')}.`);
        this.carregar(); this.salvou.emit();
        afterNextRender(() => document.getElementById('ic-resultado')?.focus(), { injector: this.injector });
      },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'importar')); this.conferir(); }
    });
  }
  async limpar() {
    if (await this.dialogo.confirmar({ titulo: 'Limpar a lista?', texto: 'Os contatos desta lista ainda não foram importados.', confirmar: 'Limpar', cancelar: 'Continuar', perigo: true })) this.esvaziar();
  }
  private esvaziar() {
    this.fontes.set([]); this.ignoradas.set([]); this.daAgenda.set(false); this.editando.set(null); this.filtro.set('todos'); this.busca.set('');
    // A declaração é de cada importação: a próxima lista pede de novo.
    this.origem.set(''); this.detalhe.set(''); this.regra.set(''); this.confirmo.set(false);
    this.mudarLista([]);
  }

  // ---------------------------------------------------------------- desfazer
  desfazer(i: ImportacaoFeita) {
    if (this.desfazendo()) return;
    this.desfazendo.set(i.id);
    const falhou = (e: unknown) => { this.desfazendo.set(null); this.toast.erro(erroAo(e, 'desfazer a importação')); };
    this.servico.efeito(i.id).subscribe({
      next: async e => {
        if (!e.apagar) { this.desfazendo.set(null); this.toast.erro(`Não há o que desfazer: ${e.motivos.join('; ')}.`); return; }
        const ficam = e.manter ? ` ${plural(e.manter, 'fica', 'ficam')} no cadastro: ${e.motivos.join('; ')}.` : '';
        const sim = await this.dialogo.confirmar({
          titulo: 'Desfazer esta importação?', texto: `${plural(e.apagar, 'paciente sai', 'pacientes saem')} do cadastro.${ficam}`,
          confirmar: `Tirar ${plural(e.apagar, 'paciente', 'pacientes')}`, cancelar: 'Manter', perigo: true
        });
        if (!sim) { this.desfazendo.set(null); return; }
        this.servico.desfazer(i.id).subscribe({
          next: r => {
            this.desfazendo.set(null); this.gravado.set(null);
            this.toast.sucesso(`Importação desfeita: ${plural(r.apagar, 'paciente saiu', 'pacientes saíram')}.`);
            this.carregar(); this.salvou.emit();
            if (this.linhas().length) this.agendar();   // quem saiu volta a ser novo
          },
          error: falhou
        });
      },
      error: falhou
    });
  }
}
