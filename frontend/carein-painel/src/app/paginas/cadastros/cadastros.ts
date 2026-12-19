import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CurrencyPipe } from '@angular/common';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { EquipeServico } from '../../nucleo/servicos/equipe.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Especialidade, MembroEquipe, Profissional, TipoConsulta } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { Situacao } from '../../nucleo/ui/situacao';
import { AcoesFormulario, ComAlteracoes, PERGUNTA_DESCARTAR, PERGUNTA_SAIR, mudou } from '../../nucleo/ui/formulario';
import { DialogoServico } from '../../nucleo/ui/dialogo';

type Aba = 'profissionais' | 'tipos' | 'especialidades';

interface FormProfissional {
  id: number | null; nome: string; registro: string; duracao: number; cor: string;
  especialidades: number[]; usuarioId: number | null; ativo: boolean; sala: string;
}
interface FormTipo { id: number | null; nome: string; duracao: number; preco: number | null; ativo: boolean; }

/** CADASTROS DO NÚCLEO CLÍNICO (Fase 2, bloco 2): quem atende, os tipos de consulta e o catálogo de
 *  especialidades. Nada se apaga — desativa-se, porque a agenda continua apontando. Toda validação é
 *  do servidor; a tela só mostra a frase que ele devolve. */
@Component({
  selector: 'app-cadastros',
  imports: [FormsModule, CurrencyPipe, Situacao, AcoesFormulario],
  templateUrl: './cadastros.html',
  styleUrl: './cadastros.css'
})
export class Cadastros implements OnInit, ComAlteracoes {
  private dialogo = inject(DialogoServico);
  private servico = inject(CadastrosServico);
  private equipe = inject(EquipeServico);
  private toast = inject(ToastServico);

  aba = signal<Aba>('profissionais');
  carregando = signal(true);
  erro = signal('');
  salvando = signal(false);

  profissionais = signal<Profissional[]>([]);
  tipos = signal<TipoConsulta[]>([]);
  especialidades = signal<Especialidade[]>([]);
  membros = signal<MembroEquipe[]>([]);

  formProf = signal<FormProfissional | null>(null);
  formTipo = signal<FormTipo | null>(null);
  /** Como cada formulário abriu: Salvar só acende com mudança; sair com mudança pergunta. */
  private origProf = signal<FormProfissional | null>(null);
  private origTipo = signal<FormTipo | null>(null);
  sujoProf = computed(() => mudou(this.formProf(), this.origProf()));
  sujoTipo = computed(() => mudou(this.formTipo(), this.origTipo()));
  temAlteracoes() { return this.sujoProf() || this.sujoTipo(); }

  /** Troca o que está aberto só depois de perguntar, se houver o que perder. */
  async pedir(acao: () => void, descartar = false) {
    if (this.temAlteracoes() && !await this.dialogo.confirmar(descartar ? PERGUNTA_DESCARTAR : PERGUNTA_SAIR)) return;
    this.formProf.set(null); this.origProf.set(null);
    this.formTipo.set(null); this.origTipo.set(null);
    acao.call(this);
  }
  trocarAba(a: Aba) { if (a !== this.aba()) this.pedir(() => this.aba.set(a)); }
  fecharProf() { this.pedir(() => this.focar('#novo-profissional'), true); }
  fecharTipo() { this.pedir(() => this.focar('#novo-tipo'), true); }
  /** Fechar o formulário devolve o foco à página, nunca ao menu. */
  private focar(seletor: string) {
    setTimeout(() => (document.querySelector(seletor) as HTMLElement | null)?.focus());
  }
  novaEspecialidade = signal('');

  ngOnInit() {
    this.carregar();
    this.equipe.listar().subscribe({ next: m => this.membros.set(m.filter(x => x.situacao !== 'inativo')), error: () => {} });
  }

  carregar() {
    let faltam = 3;
    const pronto = () => { if (--faltam === 0) this.carregando.set(false); };
    const falhou = (e: unknown) => { this.erro.set(erroAo(e, 'carregar os cadastros')); pronto(); };
    this.servico.profissionais().subscribe({ next: p => { this.profissionais.set(p); pronto(); }, error: falhou });
    this.servico.tipos().subscribe({ next: t => { this.tipos.set(t); pronto(); }, error: falhou });
    this.servico.especialidades().subscribe({ next: e => { this.especialidades.set(e); pronto(); }, error: falhou });
  }

  // ==================================================================== profissionais
  novoProfissional() {
    const f: FormProfissional = { id: null, nome: '', registro: '', duracao: 30, cor: '', especialidades: [], usuarioId: null, ativo: true, sala: '' };
    this.origProf.set(f); this.formProf.set(f);
  }

  editarProfissional(p: Profissional) {
    const f: FormProfissional = {
      id: p.id, nome: p.nome, registro: p.registro ?? '', duracao: p.duracaoPadraoMinutos, cor: p.cor,
      especialidades: p.especialidades.map(e => e.id), usuarioId: p.usuarioId, ativo: p.ativo, sala: p.sala ?? ''
    };
    this.origProf.set(f); this.formProf.set(f);
  }

  campoProf<K extends keyof FormProfissional>(campo: K, valor: FormProfissional[K]) {
    const f = this.formProf();
    if (f) this.formProf.set({ ...f, [campo]: valor });
  }

  alternarEspecialidade(id: number, marcada: boolean) {
    const f = this.formProf();
    if (!f) return;
    const lista = marcada ? [...f.especialidades, id] : f.especialidades.filter(x => x !== id);
    this.formProf.set({ ...f, especialidades: lista });
  }

  /** As opções do formulário: as ativas, mais as que o profissional já tem. */
  especialidadesDoForm(): Especialidade[] {
    const f = this.formProf();
    return this.especialidades().filter(e => e.ativa || f?.especialidades.includes(e.id));
  }

  salvarProfissional() {
    const f = this.formProf();
    if (!f) return;
    this.salvando.set(true);
    const dados = {
      nome: f.nome, registro: f.registro || null, duracaoPadraoMinutos: Number(f.duracao),
      especialidadeIds: f.especialidades, usuarioId: f.usuarioId, sala: f.sala.trim() || null
    };
    const pedido = f.id === null
      ? this.servico.criarProfissional({ ...dados, cor: f.cor || (null as unknown as string) })
      : this.servico.alterarProfissional(f.id, { ...dados, cor: f.cor, ativo: f.ativo });
    pedido.subscribe({
      next: () => { this.toast.sucesso('Profissional salvo.'); this.formProf.set(null); this.origProf.set(null); this.salvando.set(false); this.carregar(); },
      error: e => { this.toast.erro(erroAo(e, 'salvar o profissional')); this.salvando.set(false); }
    });
  }

  // ==================================================================== tipos
  novoTipo() { const f: FormTipo = { id: null, nome: '', duracao: 30, preco: null, ativo: true }; this.origTipo.set(f); this.formTipo.set(f); }

  editarTipo(t: TipoConsulta) {
    const f: FormTipo = { id: t.id, nome: t.nome, duracao: t.duracaoMinutos, preco: t.precoReferencia, ativo: t.ativo };
    this.origTipo.set(f); this.formTipo.set(f);
  }

  campoTipo<K extends keyof FormTipo>(campo: K, valor: FormTipo[K]) {
    const f = this.formTipo();
    if (f) this.formTipo.set({ ...f, [campo]: valor });
  }

  salvarTipo() {
    const f = this.formTipo();
    if (!f) return;
    this.salvando.set(true);
    const preco = f.preco === null || (f.preco as unknown) === '' ? null : Number(f.preco);
    const dados = { nome: f.nome, duracaoMinutos: Number(f.duracao), precoReferencia: preco };
    const pedido = f.id === null ? this.servico.criarTipo(dados) : this.servico.alterarTipo(f.id, { ...dados, ativo: f.ativo });
    pedido.subscribe({
      next: () => { this.toast.sucesso('Tipo de consulta salvo.'); this.formTipo.set(null); this.origTipo.set(null); this.salvando.set(false); this.carregar(); },
      error: e => { this.toast.erro(erroAo(e, 'salvar o tipo de consulta')); this.salvando.set(false); }
    });
  }

  // ==================================================================== especialidades
  criarEspecialidade() {
    this.salvando.set(true);
    this.servico.criarEspecialidade(this.novaEspecialidade()).subscribe({
      next: () => { this.novaEspecialidade.set(''); this.salvando.set(false); this.carregar(); },
      error: e => { this.toast.erro(erroAo(e, 'criar a especialidade')); this.salvando.set(false); }
    });
  }

  alternarEspecialidadeAtiva(e: Especialidade) {
    this.servico.alterarEspecialidade(e.id, e.nome, !e.ativa).subscribe({
      next: () => this.carregar(),
      error: err => this.toast.erro(erroAo(err, e.ativa ? 'desativar' : 'reativar'))
    });
  }
}
