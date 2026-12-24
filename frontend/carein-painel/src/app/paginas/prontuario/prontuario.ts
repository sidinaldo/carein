import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ProntuarioServico } from '../../nucleo/servicos/prontuario.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { CampoAnamnese, ModeloAnamnese, Prontuario, RegistroClinico } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { dataBr } from '../lgpd/lgpd';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { plural } from '../../nucleo/ui/texto';

export const TIPOS_DOCUMENTO: Record<string, string> = { exame: 'Exame', atestado: 'Atestado', receita: 'Receita', outro: 'Outro' };
const TIPOS_REGISTRO: Record<string, string> = { anamnese: 'Anamnese', evolucao: 'Evolução', adendo: 'Adendo' };

/** Salva um blob com o nome dado (download autenticado: o arquivo veio pelo HttpClient, com o token). */
function salvar(b: Blob, nome: string) {
  const url = URL.createObjectURL(b);
  const a = document.createElement('a');
  a.href = url; a.download = nome; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** O prontuário de um paciente (Fase 4, bloco 3). Tudo que é regra (quem lê, quem assina, se o texto
 *  bate com o selo) vem do servidor; a tela só mostra e pede. */
@Component({
  selector: 'app-prontuario',
  imports: [FormsModule, RouterLink, Situacao, TrazerParaVista],
  templateUrl: './prontuario.html',
  styleUrl: './prontuario.css'
})
export class ProntuarioPagina implements OnInit {
  private servico = inject(ProntuarioServico);
  private rota = inject(ActivatedRoute);
  private toast = inject(ToastServico);
  auth = inject(AuthServico);

  pacienteId = 0;
  dados = signal<Prontuario | null>(null);
  recusa = signal('');
  podeEscrever = computed(() => this.auth.pode('escrever_prontuario'));

  // novo registro: só aparece quando pedem ("Novo registro")
  novoAberto = signal(false);
  /** Registros abertos por clique. Rascunho e registro com alerta de integridade já vêm abertos. */
  abertos = signal<Set<number>>(new Set());
  // novo registro
  novoTipo = signal<'evolucao' | 'anamnese'>('evolucao');
  novoTexto = '';
  novaConsulta: number | null = null;
  modeloId: number | null = null;
  respostas: Record<string, string | null> = {};
  enviando = signal(false);

  // edição, adendo e assinatura
  editando = signal<number | null>(null);
  textoEdicao = '';
  respostasEdicao: Record<string, string | null> = {};
  adendando = signal<number | null>(null);
  textoAdendo = '';
  assinando = signal<number | null>(null);
  /** Descartar é destrutivo: pede confirmação na própria linha. */
  descartando = signal<number | null>(null);
  readonly plural = plural;

  // documentos
  arquivo: File | null = null;
  docTipo = 'exame';
  docDescricao = '';

  // modelo de anamnese
  criandoModelo = signal(false);
  modeloNome = '';
  modeloCampos: CampoAnamnese[] = [{ chave: '', rotulo: '', tipo: 'texto_longo' }];

  tiposDocumento = Object.entries(TIPOS_DOCUMENTO);

  ngOnInit() {
    this.pacienteId = Number(this.rota.snapshot.paramMap.get('id'));
    this.carregar();
  }

  carregar() {
    this.servico.abrir(this.pacienteId).subscribe({
      next: p => { this.dados.set(p); this.recusa.set(''); },
      error: e => this.recusa.set(erroAo(e, 'abrir o prontuário'))
    });
  }

  aberto(r: RegistroClinico) { return r.estado === 'rascunho' || !r.integridadeOk || this.abertos().has(r.id); }
  alternar(r: RegistroClinico) {
    const s = new Set(this.abertos());
    if (s.has(r.id)) s.delete(r.id); else s.add(r.id);
    this.abertos.set(s);
  }
  todosAbertos = computed(() => this.registrosFiltrados().every(r => this.aberto(r)));
  abrirTodos(abrir: boolean) { this.abertos.set(new Set(abrir ? this.registrosFiltrados().map(r => r.id) : [])); }

  // ---------------------------------------------------------------- linha do tempo: filtro e impressão
  readonly opcoesTipo = [
    { valor: 'todos', rotulo: 'Todos' }, { valor: 'evolucao', rotulo: 'Evoluções' },
    { valor: 'anamnese', rotulo: 'Anamneses' }, { valor: 'rascunho', rotulo: 'Rascunhos' }
  ] as const;
  filtroTipo = signal<'todos' | 'evolucao' | 'anamnese' | 'rascunho'>('todos');
  filtroProf = signal<string | null>(null);
  profissionaisDosRegistros = computed(() => [...new Set((this.dados()?.registros ?? []).map(r => r.profissional))].sort((a, b) => a.localeCompare(b, 'pt-BR')));
  registrosFiltrados = computed(() => (this.dados()?.registros ?? []).filter(r => {
    const t = this.filtroTipo();
    if (t === 'rascunho' ? r.estado !== 'rascunho' : t !== 'todos' && r.tipo !== t) return false;
    return this.filtroProf() === null || r.profissional === this.filtroProf();
  }));
  textoFiltro = computed(() => {
    const t = this.opcoesTipo.find(o => o.valor === this.filtroTipo())!.rotulo.toLowerCase();
    const n = this.registrosFiltrados().length;
    return `${n} ${n === 1 ? 'registro' : 'registros'}${this.filtroTipo() === 'todos' ? '' : ' (' + t + ')'}${this.filtroProf() ? ' de ' + this.filtroProf() : ''}`;
  });
  agoraBr() { return new Date().toLocaleString('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' }); }
  /** Imprime o que está filtrado, tudo aberto (a impressão esconde menu e botões). */
  imprimir() {
    this.abrirTodos(true);
    setTimeout(() => window.print(), 50);
  }

  /** A primeira linha do registro, para ler recolhido. */
  previa(r: RegistroClinico): string {
    const t = r.texto ?? (r.respostas ?? []).filter(c => c.valor).map(c => `${c.rotulo}: ${c.tipo === 'sim_nao' ? this.simNao(c.valor) : c.valor}`).join(' · ');
    const linha = (t ?? '').replace(/\s+/g, ' ').trim();
    return linha.length > 140 ? linha.slice(0, 139) + '…' : linha;
  }

  abrirNovo() {
    this.novoAberto.set(true);
    setTimeout(() => {
      const titulo = document.getElementById('tit-novo');
      titulo?.focus({ preventScroll: true });
      titulo?.scrollIntoView({ block: 'start', behavior: 'smooth' });
    });
  }

  modelo(): ModeloAnamnese | undefined { return this.dados()?.modelos.find(m => m.id === this.modeloId); }

  criar() {
    const tipo = this.novoTipo();
    this.enviando.set(true);
    const corpo = tipo === 'evolucao'
      ? { tipo, consultaId: this.novaConsulta, texto: this.novoTexto }
      : { tipo, consultaId: this.novaConsulta, modeloId: this.modeloId ?? undefined, respostas: this.respostas };
    this.servico.criar(this.pacienteId, corpo).subscribe({
      next: () => {
        this.enviando.set(false);
        this.novoTexto = ''; this.respostas = {}; this.novaConsulta = null;
        this.novoAberto.set(false);
        this.toast.sucesso('Rascunho salvo. Só você vê até assinar.');
        this.carregar();
      },
      error: e => { this.enviando.set(false); this.toast.erro(erroAo(e, 'salvar o registro')); }
    });
  }

  editar(r: RegistroClinico) {
    this.editando.set(r.id);
    this.textoEdicao = r.texto ?? '';
    this.respostasEdicao = Object.fromEntries((r.respostas ?? []).map(x => [x.chave, x.valor]));
  }

  salvarEdicao(r: RegistroClinico) {
    const corpo = r.tipo === 'evolucao' ? { texto: this.textoEdicao } : { respostas: this.respostasEdicao };
    this.servico.editar(this.pacienteId, r.id, corpo).subscribe({
      next: () => { this.editando.set(null); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'salvar o rascunho'))
    });
  }

  assinar(r: RegistroClinico) {
    this.servico.assinar(this.pacienteId, r.id).subscribe({
      next: () => { this.assinando.set(null); this.toast.sucesso('Assinado. A partir de agora, só adendo.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'assinar'))
    });
  }

  descartar(r: RegistroClinico) {
    this.servico.descartar(this.pacienteId, r.id).subscribe({
      next: () => { this.descartando.set(null); this.toast.sucesso('Rascunho descartado.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'descartar o rascunho'))
    });
  }

  /** Assinar adendo e anexar documento perguntam antes (nenhum dos dois se desfaz); foco no Voltar. */
  confirmandoAdendo = signal<number | null>(null);
  confirmandoAnexo = signal(false);
  pedirAdendo(r: RegistroClinico) { this.confirmandoAdendo.set(r.id); setTimeout(() => document.getElementById('adendo-voltar-' + r.id)?.focus()); }
  pedirAnexo() { if (!this.arquivo) return; this.confirmandoAnexo.set(true); setTimeout(() => document.getElementById('anexo-voltar')?.focus()); }
  adendar(r: RegistroClinico) {
    this.confirmandoAdendo.set(null);
    this.servico.adendar(this.pacienteId, r.id, this.textoAdendo).subscribe({
      next: () => { this.adendando.set(null); this.textoAdendo = ''; this.toast.sucesso('Adendo assinado.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'registrar o adendo'))
    });
  }

  escolherArquivo(ev: Event) { this.arquivo = (ev.target as HTMLInputElement).files?.[0] ?? null; this.confirmandoAnexo.set(false); }

  anexar() {
    this.confirmandoAnexo.set(false);
    if (!this.arquivo) return;
    this.servico.anexar(this.pacienteId, this.arquivo, this.docTipo, this.docDescricao).subscribe({
      next: () => { this.arquivo = null; this.docDescricao = ''; this.toast.sucesso('Documento anexado.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'anexar o documento'))
    });
  }

  baixar(id: number, tipo: string) {
    this.servico.baixar(this.pacienteId, id).subscribe({
      next: b => salvar(b, `${tipo}-${id}`),
      error: e => this.toast.erro(erroAo(e, 'baixar o documento'))
    });
  }

  exportar() {
    this.servico.exportar(this.pacienteId).subscribe({
      next: b => salvar(b, `prontuario-paciente-${this.pacienteId}.zip`),
      error: e => this.toast.erro(erroAo(e, 'exportar o prontuário'))
    });
  }

  adicionarCampo() { this.modeloCampos = [...this.modeloCampos, { chave: '', rotulo: '', tipo: 'texto' }]; }
  removerCampo(i: number) { this.modeloCampos = this.modeloCampos.filter((_, j) => j !== i); }

  salvarModelo() {
    this.servico.criarModelo({ nome: this.modeloNome, especialidadeId: null, campos: this.modeloCampos, ativo: true }).subscribe({
      next: m => {
        this.criandoModelo.set(false); this.modeloNome = ''; this.modeloCampos = [{ chave: '', rotulo: '', tipo: 'texto_longo' }];
        this.toast.sucesso('Modelo criado.'); this.carregar(); this.modeloId = m.id; this.novoTipo.set('anamnese');
      },
      error: e => this.toast.erro(erroAo(e, 'criar o modelo'))
    });
  }

  tipo(t: string) { return TIPOS_REGISTRO[t] ?? t; }
  tipoDoc(t: string) { return TIPOS_DOCUMENTO[t] ?? t; }
  br(s: string | null) { return s ? dataBr(s) : '—'; }
  kb(n: number) { return n >= 1024 * 1024 ? `${(n / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`; }
  simNao(v: string | null) { return v === 'sim' ? 'Sim' : v === 'nao' ? 'Não' : '—'; }
}
