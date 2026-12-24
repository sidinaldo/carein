import { Component, DestroyRef, Injector, afterNextRender, computed, inject, input, output, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { ConferenciaQuemAtende, LimiteDeQuemAtende, LinhaConferida, LinhaQuemAtende, ProfissionalNoGuia, QuemAtendeGravado } from '../../nucleo/modelos';
import { ImplantacaoServico } from '../../nucleo/servicos/implantacao.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { AcoesFormulario } from '../../nucleo/ui/formulario';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural } from '../../nucleo/ui/texto';

type Campo = keyof LinhaQuemAtende;
/** A linha na tela. `vistos`: os campos por onde a pessoa já passou (o que veio de planilha mostra tudo). */
interface Linha extends LinhaQuemAtende { id: number; vistos: ReadonlySet<Campo>; }

const CAMPOS: Campo[] = ['nome', 'especialidades', 'registro', 'duracao', 'email', 'acesso', 'papel'];
/** Quanto esperar depois da última tecla para conferir. */
const ESPERA = 450;

/** ===================== QUEM ATENDE, EM LOTE =====================
 *  Colar, enviar a planilha ou digitar: tudo cai na mesma lista editável, que o servidor confere a cada
 *  mudança. A tela não repete regra nenhuma (duração, e-mail, limite do plano): mostra no campo o que ele
 *  respondeu. Só grava com a lista inteira certa.
 *  ================================================================ */
@Component({
  selector: 'app-quem-atende',
  imports: [FormsModule, DatePipe, AcoesFormulario, Situacao],
  templateUrl: './quem-atende.html',
  styleUrl: './quem-atende.css'
})
export class QuemAtendeEmLote {
  private servico = inject(ImplantacaoServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  private injector = inject(Injector);
  limite = input.required<LimiteDeQuemAtende>();
  cadastrados = input<ProfissionalNoGuia[]>([]);
  salvou = output<void>();

  linhas = signal<Linha[]>([]);
  private conferencia = signal<{ de: Linha[]; r: ConferenciaQuemAtende } | null>(null);
  erroConferencia = signal('');
  colando = signal(false);
  texto = signal('');
  lendo = signal(false);
  erroLeitura = signal('');
  ignoradas = signal<string[]>([]);
  salvando = signal(false);
  gravado = signal<QuemAtendeGravado | null>(null);
  private proximoId = 1;
  private espera?: ReturnType<typeof setTimeout>;
  private conferindo?: Subscription;

  readonly plural = plural;

  constructor() { inject(DestroyRef).onDestroy(() => { clearTimeout(this.espera); this.conferindo?.unsubscribe(); }); }

  /** A última resposta, por linha. Continua na tela enquanto a próxima não chega. */
  private porId = computed(() => {
    const c = this.conferencia();
    return new Map<number, LinhaConferida>(c?.de.map((l, i) => [l.id, c.r.linhas[i]]));
  });
  emDia = computed(() => this.conferencia()?.de === this.linhas());
  resultado = computed(() => this.conferencia()?.r ?? null);
  vagas = computed(() => { const l = this.limite(); return l.limite === null ? null : Math.max(0, l.limite - l.ativos); });
  impedimento = computed(() => {
    if (!this.linhas().length) return '';
    if (this.erroConferencia()) return 'a lista ainda não foi conferida.';
    const c = this.resultado();
    if (!this.emDia() || !c) return 'espere a conferência da lista.';
    if (c.comErro) return `corrija ${plural(c.comErro, 'linha', 'linhas')}.`;
    if (c.impedimento) return c.impedimento;
    return c.novos ? '' : 'todas as pessoas da lista já estão na clínica.';
  });
  textoSalvar = computed(() => { const n = this.resultado()?.novos ?? 0; return n ? `Cadastrar ${plural(n, 'pessoa', 'pessoas')}` : 'Cadastrar'; });
  nomes = computed(() => this.cadastrados().map(p => p.nome).join(', '));
  temAlteracoes() { return this.linhas().length > 0; }

  conferida(l: Linha) { return this.porId().get(l.id); }
  erro(l: Linha, c: Campo): string { return l.vistos.has(c) ? this.conferida(l)?.erros[c] ?? '' : ''; }
  situacao(l: Linha): { estado: string; texto: string } {
    const c = this.conferida(l);
    if (!c || !this.emDia()) return { estado: 'tom_neutro', texto: 'Conferindo…' };
    if (c.situacao === 'ja_cadastrado') return { estado: 'tom_neutro', texto: 'Já está na clínica' };
    if (c.situacao === 'novo') return { estado: 'tom_ok', texto: 'Pronta' };
    return Object.keys(c.erros).some(k => l.vistos.has(k as Campo)) ? { estado: 'tom_perigo', texto: 'Corrigir' } : { estado: 'tom_neutro', texto: 'Falta preencher' };
  }

  // ---------------------------------------------------------------- montar a lista
  adicionar() {
    const id = this.proximoId++;
    this.mudarLista([...this.linhas(), { id, nome: '', especialidades: '', registro: '', duracao: '30', email: '', acesso: 'sem', papel: 'medico', vistos: new Set() }]);
    afterNextRender(() => document.getElementById(`qa-nome-${id}`)?.focus(), { injector: this.injector });
  }
  remover(id: number) { this.mudarLista(this.linhas().filter(l => l.id !== id)); }
  mudar(id: number, campo: Campo, valor: string) {
    this.mudarLista(this.linhas().map(l => {
      if (l.id !== id) return l;
      const n = { ...l, [campo]: valor };
      // Escolher convite mostra o e-mail vazio como campo a preencher, não como erro.
      if (campo === 'acesso') n.vistos = new Set([...l.vistos].filter(c => c !== 'email'));
      return n;
    }));
  }
  tocar(id: number, campo: Campo) {
    const antes = this.linhas();
    if (antes.find(l => l.id === id)?.vistos.has(campo)) return;
    const depois = antes.map(l => l.id === id ? { ...l, vistos: new Set(l.vistos).add(campo) } : l);
    // Só muda o que aparece: a conferência em mãos continua valendo.
    const c = this.conferencia();
    if (c?.de === antes) this.conferencia.set({ ...c, de: depois });
    this.linhas.set(depois);
    if (c?.de !== antes) this.agendar();
  }
  private mudarLista(l: Linha[]) { this.gravado.set(null); this.linhas.set(l); this.agendar(); }

  escolherArquivo(campo: HTMLInputElement) {
    const f = campo.files?.[0];
    campo.value = '';   // o mesmo arquivo, corrigido, pode ser escolhido de novo
    if (f) this.ler(f);
  }
  ler(origem: File | string) {
    if (this.lendo() || (typeof origem === 'string' && !origem.trim())) return;
    this.lendo.set(true); this.erroLeitura.set('');
    this.servico.ler(origem).subscribe({
      next: r => {
        this.lendo.set(false); this.colando.set(false); this.texto.set(''); this.ignoradas.set(r.colunasIgnoradas);
        const novas = r.linhas.map(c => ({ ...c.linha, duracao: c.linha.duracao ?? '30', id: this.proximoId++, vistos: new Set(CAMPOS) }));
        this.mudarLista([...this.linhas().filter(l => l.nome?.trim()), ...novas]);
      },
      error: e => { this.lendo.set(false); this.erroLeitura.set(erroAo(e, 'ler a lista')); }
    });
  }
  /** Um CSV que o Excel em português abre direto, com acento. */
  baixarModelo() {
    const csv = '\uFEFFNome;Especialidade;Registro;Duração;E-mail;Papel\r\nDra. Ana Exemplo;Cardiologia;CRM 1234;30;ana@exemplo.com;Médico\r\n';
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
    Object.assign(document.createElement('a'), { href: url, download: 'quem-atende.csv' }).click();
    setTimeout(() => URL.revokeObjectURL(url));
  }

  // ---------------------------------------------------------------- conferir e gravar
  private agendar() {
    clearTimeout(this.espera); this.conferindo?.unsubscribe();
    this.erroConferencia.set('');
    if (!this.linhas().length) { this.conferencia.set(null); this.ignoradas.set([]); return; }
    this.espera = setTimeout(() => this.conferir(), ESPERA);
  }
  conferir() {
    const de = this.linhas();
    this.erroConferencia.set('');
    this.conferindo = this.servico.conferir(de.map(l => this.enviar(l))).subscribe({
      next: r => this.conferencia.set({ de: this.linhas(), r }),
      error: e => this.erroConferencia.set(erroAo(e, 'conferir a lista'))
    });
  }
  private enviar(l: Linha): LinhaQuemAtende { return Object.fromEntries(CAMPOS.map(c => [c, l[c]])) as unknown as LinhaQuemAtende; }

  gravar() {
    if (this.salvando() || this.impedimento()) return;
    this.salvando.set(true);
    this.servico.gravar(this.linhas().map(l => this.enviar(l))).subscribe({
      next: r => {
        this.salvando.set(false); this.linhas.set([]); this.conferencia.set(null); this.ignoradas.set([]);
        this.gravado.set(r);
        this.toast.sucesso(`${plural(r.criados, 'pessoa cadastrada', 'pessoas cadastradas')}.`);
        this.salvou.emit();
      },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'cadastrar')); this.conferir(); }
    });
  }
  async limpar() {
    if (await this.dialogo.confirmar({ titulo: 'Limpar a lista?', texto: 'As pessoas desta lista ainda não foram cadastradas.', confirmar: 'Limpar', cancelar: 'Continuar', perigo: true })) this.mudarLista([]);
  }

  // ---------------------------------------------------------------- convites
  endereco(token: string) { return `${location.origin}/convite#${token}`; }
  copiar(texto: string, feito: string) {
    const falhou = () => this.toast.erro('O navegador não deixou copiar. Selecione o link e copie.');
    if (!navigator.clipboard) { falhou(); return; }
    navigator.clipboard.writeText(texto).then(() => this.toast.sucesso(feito), falhou);
  }
}
