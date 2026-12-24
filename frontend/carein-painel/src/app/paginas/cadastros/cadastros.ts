import { PrenderFoco } from '../../nucleo/ui/prender-foco';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CurrencyPipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { FecharComEscape } from '../../nucleo/ui/fechar-com-escape';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { EquipeServico } from '../../nucleo/servicos/equipe.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Especialidade, MembroEquipe, OpcoesProfissional, Profissional, TipoConsulta } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { Situacao } from '../../nucleo/ui/situacao';
import { AcoesFormulario, ComAlteracoes, PERGUNTA_DESCARTAR, PERGUNTA_SAIR, mudou } from '../../nucleo/ui/formulario';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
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
  imports: [PrenderFoco, FormsModule, CurrencyPipe, RouterLink, Situacao, AcoesFormulario, FecharComEscape, TrazerParaVista, VALIDACAO],
  templateUrl: './cadastros.html',
  styleUrl: './cadastros.css'
})
export class Cadastros implements OnInit, ComAlteracoes {
  private dialogo = inject(DialogoServico);
  private servico = inject(CadastrosServico);
  private equipe = inject(EquipeServico);
  private toast = inject(ToastServico);
  /** O modelo muda o tipo da clínica: só quem configura a clínica o vê. */
  readonly usaModelo = inject(AuthServico).pode('configurar_clinica');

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
  novaEspecialidade = signal('');
  criandoEsp = signal(false);
  sujoEsp = computed(() => this.criandoEsp() && !!this.novaEspecialidade().trim());
  temAlteracoes() { return this.sujoProf() || this.sujoTipo() || this.sujoEsp(); }

  vProf = new Validacao<'nome'>(() => ({ nome: this.formProf()?.nome.trim() ? '' : 'Informe o nome do profissional: é como ele aparece na agenda.' }));
  vTipo = new Validacao<'nome' | 'duracao' | 'preco'>(() => {
    const f = this.formTipo(), min = Number(f?.duracao), preco = f?.preco as unknown;
    return {
      nome: f?.nome.trim() ? '' : 'Informe o nome do tipo. Ex.: Primeira vez.',
      duracao: Number.isInteger(min) && min >= 5 && min <= 480 && min % 5 === 0 ? '' : 'Informe a duração de 5 a 480 minutos, de 5 em 5.',
      preco: preco === null || preco === '' || Number(preco) >= 0 ? '' : 'O preço não pode ser negativo. Deixe em branco se não quiser informar.'
    };
  });
  vEsp = new Validacao<'nome'>(() => ({ nome: this.novaEspecialidade().trim() ? '' : 'Escreva o nome da especialidade.' }));

  /** Troca o que está aberto só depois de perguntar, se houver o que perder. */
  async pedir(acao: () => void, descartar = false) {
    if (this.temAlteracoes() && !await this.dialogo.confirmar(descartar ? PERGUNTA_DESCARTAR : PERGUNTA_SAIR)) return;
    this.formProf.set(null); this.origProf.set(null);
    this.formTipo.set(null); this.origTipo.set(null);
    this.criandoEsp.set(false); this.novaEspecialidade.set('');
    this.vProf.limpar(); this.vTipo.limpar(); this.vEsp.limpar();
    acao.call(this);
  }
  trocarAba(a: Aba) { if (a !== this.aba()) this.pedir(() => this.aba.set(a)); }
  fecharProf() {
    const volta = this.origemPainel;
    this.pedir(() => { if (volta?.isConnected) setTimeout(() => volta.focus()); else this.focar('#novo-profissional'); }, true);
  }
  fecharTipo() { this.pedir(() => this.focar('#novo-tipo'), true); }
  fecharEsp() { this.pedir(() => this.focar('#nova-especialidade'), true); }
  abrirEspecialidade() { this.criandoEsp.set(true); this.focar('#nova-esp'); }
  /** Fechar o formulário devolve o foco à página, nunca ao menu. */
  private focar(seletor: string) {
    setTimeout(() => (document.querySelector(seletor) as HTMLElement | null)?.focus());
  }

  /** Paleta fechada, durações comuns e salas já usadas: vêm do servidor. */
  opcoes = signal<OpcoesProfissional>({ cores: [], duracoes: [15, 20, 30, 40, 60], salas: [] });
  buscaEsp = signal('');
  /** Linha com a desativação aberta (pede o motivo antes). */
  desativando = signal<number | null>(null);
  motivo = signal('');
  readonly motivos = [
    { id: 'saiu', rotulo: 'Saiu da clínica' },
    { id: 'afastado', rotulo: 'Férias ou afastamento' },
    { id: 'outro', rotulo: 'Outro motivo' }
  ];
  /** Quem abriu o painel: o foco volta para ele ao fechar. */
  private origemPainel: HTMLElement | null = null;

  ngOnInit() {
    this.carregar();
    this.servico.opcoesProfissional().subscribe({ next: o => this.opcoes.set(o), error: () => {} });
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
    this.abrirPainel(f);
  }
  private abrirPainel(f: FormProfissional) {
    const ativo = document.activeElement;
    this.origemPainel = ativo instanceof HTMLElement ? ativo : null;
    this.buscaEsp.set('');
    this.origProf.set(f); this.formProf.set(f);
    setTimeout(() => document.getElementById('pnome')?.focus());
  }

  editarProfissional(p: Profissional) {
    const f: FormProfissional = {
      id: p.id, nome: p.nome, registro: p.registro ?? '', duracao: p.duracaoPadraoMinutos, cor: p.cor,
      especialidades: p.especialidades.map(e => e.id), usuarioId: p.usuarioId, ativo: p.ativo, sala: p.sala ?? ''
    };
    this.abrirPainel(f);
  }

  /** A duração gravada fora das opções comuns continua escolhível. */
  duracoesDoForm(): number[] {
    const d = Number(this.formProf()?.duracao ?? 30), base = this.opcoes().duracoes;
    return base.includes(d) ? base : [...base, d].sort((a, b) => a - b);
  }
  /** A paleta fechada; uma cor antiga fora dela aparece como "atual" até trocar. */
  coresDoForm(): string[] {
    const c = this.formProf()?.cor?.toLowerCase(), base = this.opcoes().cores;
    return !c || base.includes(c) ? base : [c, ...base];
  }
  nomeCor(cor: string) {
    const nomes: Record<string, string> = { '#2563eb': 'azul', '#059669': 'verde', '#d97706': 'laranja', '#7c3aed': 'roxo',
      '#db2777': 'rosa', '#0891b2': 'azul-piscina', '#65a30d': 'verde-oliva', '#dc2626': 'vermelho' };
    return nomes[cor.toLowerCase()] ?? 'cor atual';
  }
  iniciais(nome: string) {
    const partes = nome.replace(/^(dra?|dr\(a\))\.?\s+/i, '').split(/\s+/).filter(Boolean);
    return ((partes[0]?.[0] ?? '') + (partes.length > 1 ? partes[partes.length - 1][0] : '')).toUpperCase() || '?';
  }
  /** Especialidades: as escolhidas viram chips; a busca mostra as outras ativas. */
  escolhidas(): Especialidade[] {
    const f = this.formProf();
    return f ? this.especialidades().filter(e => f.especialidades.includes(e.id)) : [];
  }
  sugeridas(): Especialidade[] {
    const f = this.formProf(), q = this.normal(this.buscaEsp());
    if (!f) return [];
    return this.especialidades().filter(e => e.ativa && !f.especialidades.includes(e.id) && (!q || this.normal(e.nome).includes(q)));
  }
  private normal(t: string) { return t.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim(); }

  // ---- ações rápidas na linha
  pedirDesativar(p: Profissional) { this.motivo.set(''); this.desativando.set(p.id); setTimeout(() => document.getElementById(`motivo-${p.id}-saiu`)?.focus()); }
  cancelarDesativar() { const id = this.desativando(); this.desativando.set(null); if (id) this.focar(`#desativar-${id}`); }
  desativar(p: Profissional) {
    if (!this.motivo() || this.salvando()) return;
    this.salvando.set(true);
    this.servico.desativarProfissional(p.id, this.motivo()).subscribe({
      next: r => {
        this.salvando.set(false); this.desativando.set(null);
        this.toast.sucesso(r.consultasMarcadas
          ? `${p.nome} desativado. ${r.consultasMarcadas} ${r.consultasMarcadas === 1 ? 'consulta marcada continua' : 'consultas marcadas continuam'} na agenda: remarque com outro profissional.`
          : `${p.nome} desativado. Sai das opções da agenda; o histórico continua.`);
        this.carregar();
      },
      error: e => { this.toast.erro(erroAo(e, 'desativar o profissional')); this.salvando.set(false); }
    });
  }
  reativar(p: Profissional) {
    this.servico.alterarProfissional(p.id, { nome: p.nome, registro: p.registro, duracaoPadraoMinutos: p.duracaoPadraoMinutos, cor: p.cor,
      especialidadeIds: p.especialidades.map(e => e.id), usuarioId: p.usuarioId, ativo: true, sala: p.sala ?? null }).subscribe({
      next: () => { this.toast.sucesso(`${p.nome} reativado.`); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'reativar o profissional'))
    });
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
    if (!f || this.salvando() || !this.vProf.conferir()) return;
    this.salvando.set(true);
    const dados = {
      nome: f.nome, registro: f.registro || null, duracaoPadraoMinutos: Number(f.duracao),
      especialidadeIds: f.especialidades, usuarioId: f.usuarioId, sala: f.sala.trim() || null
    };
    const pedido = f.id === null
      ? this.servico.criarProfissional({ ...dados, cor: f.cor || (null as unknown as string) })
      : this.servico.alterarProfissional(f.id, { ...dados, cor: f.cor, ativo: f.ativo });
    pedido.subscribe({
      next: () => {
        this.toast.sucesso('Profissional salvo.'); this.formProf.set(null); this.origProf.set(null); this.salvando.set(false); this.carregar();
        this.servico.opcoesProfissional().subscribe({ next: o => this.opcoes.set(o), error: () => {} });
        const volta = this.origemPainel; if (volta?.isConnected) setTimeout(() => volta.focus()); else this.focar('#novo-profissional');
      },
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
    if (!f || this.salvando() || !this.vTipo.conferir()) return;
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
    if (this.salvando() || !this.vEsp.conferir()) return;
    this.salvando.set(true);
    this.servico.criarEspecialidade(this.novaEspecialidade()).subscribe({
      next: () => { this.novaEspecialidade.set(''); this.criandoEsp.set(false); this.salvando.set(false); this.focar('#nova-especialidade'); this.carregar(); },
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
