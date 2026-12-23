import { Component, ElementRef, Injector, OnInit, afterNextRender, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { NgTemplateOutlet } from '@angular/common';
import { Observable } from 'rxjs';
import { ModelosServico } from '../../nucleo/servicos/modelos.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { ContaDosModelos, ModeloMensagem } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { PERGUNTA_DESCARTAR } from '../../nucleo/ui/formulario';
import { RouterLink } from '@angular/router';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { avisoTelefone, mascaraTelefone, telefoneBr } from '../../nucleo/ui/texto';

const CHAVE_NUMERO_TESTE = 'carein.numeroTeste';

/** OS TEMPLATES DA API OFICIAL (Fase 1, bloco 5).
 *
 *  Só abre quando o servidor diz que ela existe (`guardaTemplates`: oficial liberado pelo operador e
 *  um número oficial). Só utilidade — lembrete, confirmação, aviso. As ações de cada template
 *  (`podeEditar`, `podeSubmeter`…) vêm decididas: a tela só desenha.
 *
 *  A decisão da Meta chega sozinha (webhook e a consulta de reforço do servidor); "Atualizar status"
 *  pergunta à Meta na hora por um template em revisão.
 *
 *  O desenho é o da tela de Modelos do Nexora: um cartão por conta da Meta, lista compacta, criar no
 *  topo, editar e apagar na própria linha, conta sem número em "Arquivados". Daqui são a prévia com
 *  dados de exemplo e o teste no próprio WhatsApp; não há categoria, porque só se cria utilidade. */
@Component({
  selector: 'app-modelos',
  imports: [FormsModule, NgTemplateOutlet, RouterLink, Situacao, TrazerParaVista, VALIDACAO],
  templateUrl: './modelos.html',
  styleUrl: './modelos.css'
})
export class Modelos implements OnInit {
  private servico = inject(ModelosServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  private injetor = inject(Injector);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);

  contas = signal<ContaDosModelos[]>([]);
  escolherConta = signal(false);
  variaveis = signal<string[]>([]);
  /** O valor de exemplo de cada variável (vem do servidor) para a prévia ao vivo. */
  exemplos = signal<Record<string, string>>({});
  /** O rascunho como o paciente vai ler, enquanto se escreve. */
  previaForm = computed(() => this.preencher(this.corpo()));
  carregando = signal(true);
  erro = signal('');

  /** Contas sem número da clínica (`semNumero`, do servidor) não enviam: ficam em "Arquivados". */
  aba = signal<'em-uso' | 'arquivados'>('em-uso');
  temArquivados = computed(() => this.contas().some(c => c.semNumero));
  abaAtual = computed(() => this.temArquivados() ? this.aba() : 'em-uso');
  contasDaAba = computed(() => this.contas().filter(c => c.semNumero === (this.abaAtual() === 'arquivados')));

  /** O formulário aberto: `'novo'`, o id do rascunho em edição, ou nenhum. */
  editando = signal<number | 'novo' | null>(null);
  /** A recusa do servidor fica no formulário, que continua aberto. */
  erroForm = signal('');
  nome = signal('');
  corpo = signal('');
  wabaId = signal<string | null>(null);
  v = new Validacao<'conta' | 'nome' | 'corpo'>(() => ({
    conta: this.editando() === 'novo' && !this.wabaId() ? 'Escolha em qual conta da Meta criar.' : '',
    nome: this.nome().trim() ? '' : 'Dê um nome ao modelo. Ex.: lembrete da consulta.',
    corpo: this.corpo().trim() ? '' : 'Escreva o texto do modelo.'
  }));
  salvando = signal(false);
  ocupadoId = signal<number | null>(null);
  confirmarExclusaoId = signal<number | null>(null);

  contasComNumero = computed(() => this.contas().filter(c => !c.semNumero));
  podeCriar = computed(() => this.contasComNumero().length > 0);
  /** Um gesto de cada vez: com formulário, confirmação ou teste aberto, os outros botões esperam. */
  ocupado = computed(() => this.editando() !== null || this.confirmarExclusaoId() !== null || this.testandoId() !== null);
  parado(m: ModeloMensagem) { return this.ocupado() || this.ocupadoId() === m.id; }
  podeTestar(m: ModeloMensagem, conta: ContaDosModelos) { return m.status === 'aprovado' && !conta.semNumero; }

  /** O modelo com o texto inteiro à vista; a lista corta em 3 linhas. */
  textoAbertoId = signal<number | null>(null);
  textoLongo(m: ModeloMensagem) { const t = m.previa ?? m.corpo; return t.length > 200 || t.split('\n').length > 3; }

  ngOnInit() { this.carregar(); }

  /** "pt_BR" é o código da Meta; a recepção lê o idioma. */
  idioma(codigo: string) { return ({ pt_BR: 'Português', en_US: 'Inglês', es: 'Espanhol' } as Record<string, string>)[codigo] ?? codigo; }

  categoria(codigo: string) { return ({ utility: 'Utilidade', marketing: 'Marketing', authentication: 'Autenticação' } as Record<string, string>)[codigo] ?? codigo; }
  telefone(numero: string) { return telefoneBr(numero); }
  nomesDosNumeros(c: ContaDosModelos) { return c.numeros.map(n => n.nome).join(', '); }

  /** Troca {{nome}} pelo exemplo; variável desconhecida fica visível como está (o servidor recusa ao salvar). */
  preencher(texto: string): string {
    const ex = this.exemplos();
    // Sem {{hora}} no texto, a {{data}} já sai com a hora ("seg 21/12 às 15:30"), como no envio.
    const semHora = !/\{\{\s*hora\s*\}\}/i.test(texto);
    return texto.replace(/\{\{\s*([^{}]*?)\s*\}\}/g, (todo, v: string) => {
      const chave = v.toLowerCase();
      return (chave === 'data' && semHora ? ex['data_e_hora'] : undefined) ?? ex[chave] ?? todo;
    });
  }

  carregar() {
    this.servico.listar().subscribe({
      next: r => {
        this.contas.set(r.contas);
        this.escolherConta.set(r.escolherConta);
        this.variaveis.set(r.variaveisPermitidas);
        this.exemplos.set(r.exemplos ?? {});
        this.erro.set('');
        this.carregando.set(false);
      },
      error: e => {
        this.erro.set(erroAo(e, 'carregar os modelos'));
        this.carregando.set(false);
      }
    });
  }

  /** `wabaId`: o "Criar modelo" da conta vazia já vem com a conta dela escolhida. */
  novo(wabaId: string | null = null) {
    this.wabaId.set(wabaId ?? (this.escolherConta() ? null : this.contasComNumero()[0]?.wabaId ?? null));
    this.aba.set('em-uso');
    this.abrirFormulario('novo', '', '', 'novo');
  }

  editar(m: ModeloMensagem) { this.abrirFormulario(m.id, m.nome, m.corpo, `editar-${m.id}`); }

  private abrirFormulario(alvo: number | 'novo', nome: string, corpo: string, origem: string) {
    this.origemDoFoco = origem;
    this.nome.set(nome);
    this.corpo.set(corpo);
    this.inicial = { nome, corpo };
    this.erroForm.set('');
    this.v.limpar();
    this.editando.set(alvo);
    this.focar('#tnome');
  }

  /** Nome e texto como o formulário abriu: Cancelar com algo diferente pergunta antes de descartar. */
  private inicial = { nome: '', corpo: '' };
  async cancelar() {
    if (this.salvando()) return;
    const preenchido = this.nome() !== this.inicial.nome || this.corpo() !== this.inicial.corpo;
    if (preenchido && !await this.dialogo.confirmar({ ...PERGUNTA_DESCARTAR, titulo: 'Descartar este modelo?',
      texto: 'O nome e o texto do modelo ainda não foram salvos e serão perdidos.' })) return;
    this.fecharFormulario();
  }
  private fecharFormulario() { this.editando.set(null); this.erroForm.set(''); this.devolverFoco(); }

  marcador(variavel: string) { return `{{${variavel}}}`; }

  /** Põe a variável onde está o cursor: digitar as chaves à mão é o jeito mais fácil de errar. */
  inserir(variavel: string, campo: HTMLTextAreaElement) {
    const texto = this.corpo();
    const inicio = campo.selectionStart ?? texto.length;
    const fim = campo.selectionEnd ?? texto.length;
    const novo = texto.slice(0, inicio) + this.marcador(variavel) + texto.slice(fim);
    if (novo.length > campo.maxLength) { this.erroForm.set(`O texto vai até ${campo.maxLength} letras.`); return; }
    this.corpo.set(novo);
    this.v.digitar('corpo');
    const posicao = inicio + this.marcador(variavel).length;
    // O ngModel escreve no campo depois da renderização; o cursor só pode ser posto em seguida.
    afterNextRender(() => setTimeout(() => { campo.focus(); campo.setSelectionRange(posicao, posicao); }), { injector: this.injetor });
  }

  salvar() {
    const alvo = this.editando();
    if (alvo === null || this.salvando()) return;
    if (!this.v.conferir()) { this.focar(this.v.erro('conta') ? '#tconta' : this.v.erro('nome') ? '#tnome' : '#tcorpo'); return; }
    const dados = { nome: this.nome(), corpo: this.corpo(), wabaId: this.wabaId() };
    this.salvando.set(true);
    this.erroForm.set('');
    const pedido: Observable<unknown> = alvo === 'novo' ? this.servico.criar(dados) : this.servico.editar(alvo, dados);
    pedido.subscribe({
      next: () => {
        this.salvando.set(false);
        this.fecharFormulario();
        this.toast.sucesso('Rascunho salvo. Quando estiver pronto, envie para a revisão da Meta.');
        this.carregar();
      },
      error: (e: unknown) => { this.salvando.set(false); this.erroForm.set(erroAo(e, 'salvar o modelo')); }
    });
  }

  submeter(m: ModeloMensagem) {
    this.ocupadoId.set(m.id);
    this.servico.submeter(m.id).subscribe({
      next: r => {
        this.ocupadoId.set(null);
        this.toast.sucesso(r.status === 'aprovado' ? 'A Meta já aprovou este modelo.' : 'Enviado para a revisão da Meta. A resposta costuma levar de minutos a um dia.');
        this.carregar();
      },
      error: e => { this.ocupadoId.set(null); this.toast.erro(erroAo(e, 'enviar o modelo à Meta')); }
    });
  }

  atualizar(m: ModeloMensagem) {
    this.ocupadoId.set(m.id);
    this.servico.atualizar(m.id).subscribe({
      next: () => { this.ocupadoId.set(null); this.carregar(); },
      error: e => { this.ocupadoId.set(null); this.toast.erro(erroAo(e, 'consultar a Meta')); }
    });
  }

  // ---------------------------------------------------------------- testar no próprio número
  testandoId = signal<number | null>(null);
  numeroTeste = signal(localStorage.getItem(CHAVE_NUMERO_TESTE) ?? '');
  erroTeste = signal('');
  enviandoTeste = signal(false);
  abrirTeste(m: ModeloMensagem) {
    this.origemDoFoco = `testar-${m.id}`;
    this.erroTeste.set('');
    this.testandoId.set(m.id);
    this.focar(`#teste-${m.id}`);
  }
  fecharTeste() { this.testandoId.set(null); this.devolverFoco(); }
  digitarNumeroTeste(v: string) { this.erroTeste.set(''); this.numeroTeste.set(mascaraTelefone(v)); }
  avisoNumeroTeste = computed(() => avisoTelefone(this.numeroTeste()) || (this.numeroTeste() ? '' : 'Digite o celular que vai receber o teste.'));
  conferirNumeroTeste() { this.erroTeste.set(this.avisoNumeroTeste()); }
  enviarTeste(m: ModeloMensagem) {
    const aviso = this.avisoNumeroTeste();
    if (aviso) { this.erroTeste.set(aviso); this.focar(`#teste-${m.id}`); return; }
    this.enviandoTeste.set(true);
    this.servico.testar(m.id, this.numeroTeste()).subscribe({
      next: r => {
        this.enviandoTeste.set(false); this.fecharTeste();
        localStorage.setItem(CHAVE_NUMERO_TESTE, this.numeroTeste());
        this.toast.sucesso(`Teste enviado para ${r.para}. Confira no WhatsApp.`);
      },
      error: e => { this.enviandoTeste.set(false); this.erroTeste.set(erroAo(e, 'enviar o teste')); }
    });
  }

  /** Abre a confirmação na linha, com o foco em "Cancelar": o lado seguro de um Enter distraído. */
  pedirExclusao(m: ModeloMensagem) {
    this.origemDoFoco = `apagar-${m.id}`;
    this.confirmarExclusaoId.set(m.id);
    this.focar(`[data-foco="cancelar-${m.id}"]`);
  }
  cancelarExclusao() {
    if (this.ocupadoId() !== null) return;
    this.confirmarExclusaoId.set(null);
    this.devolverFoco();
  }

  /** Apagar só chega aqui pela confirmação na linha (`.confirmar`). */
  excluir(m: ModeloMensagem) {
    if (this.ocupadoId() !== null || this.confirmarExclusaoId() !== m.id) return;
    this.ocupadoId.set(m.id);
    const fechar = () => { this.ocupadoId.set(null); this.confirmarExclusaoId.set(null); };
    this.servico.excluir(m.id).subscribe({
      next: () => { fechar(); this.origemDoFoco = null; this.toast.sucesso('Modelo apagado.'); this.carregar(); },
      error: e => { fechar(); this.devolverFoco(); this.toast.erro(erroAo(e, 'apagar o modelo')); }
    });
  }

  // ---------------------------------------------------------------- foco
  /** A chave (`data-foco`) do botão que abriu algo, e não o elemento: ao fechar, o botão é outro. */
  private origemDoFoco: string | null = null;
  private devolverFoco() {
    const chave = this.origemDoFoco;
    this.origemDoFoco = null;
    if (chave) this.focar(`[data-foco="${chave}"]`);
  }
  private focar(seletor: string) {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(seletor)?.focus(), { injector: this.injetor });
  }
}
