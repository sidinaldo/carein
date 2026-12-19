import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { Observable } from 'rxjs';
import { ModelosServico } from '../../nucleo/servicos/modelos.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { ContaDosModelos, ModeloMensagem } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { PERGUNTA_DESCARTAR } from '../../nucleo/ui/formulario';
import { RouterLink } from '@angular/router';
import { Situacao } from '../../nucleo/ui/situacao';
import { avisoTelefone, mascaraTelefone } from '../../nucleo/ui/texto';

const CHAVE_NUMERO_TESTE = 'carein.numeroTeste';

/** OS TEMPLATES DA API OFICIAL (Fase 1, bloco 5).
 *
 *  Só abre quando o servidor diz que ela existe (`guardaTemplates`: oficial liberado pelo operador e
 *  um número oficial). Só utilidade — lembrete, confirmação, aviso. As ações de cada template
 *  (`podeEditar`, `podeSubmeter`…) vêm decididas: a tela só desenha.
 *
 *  A decisão da Meta chega sozinha (webhook e a consulta de reforço do servidor); "Atualizar"
 *  pergunta à Meta na hora por um template em revisão. */
@Component({
  selector: 'app-modelos',
  imports: [FormsModule, DatePipe, RouterLink, Situacao],
  templateUrl: './modelos.html',
  styleUrl: './modelos.css'
})
export class Modelos implements OnInit {
  private servico = inject(ModelosServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);

  contas = signal<ContaDosModelos[]>([]);
  escolherConta = signal(false);
  variaveis = signal<string[]>([]);
  /** O valor de exemplo de cada variável (vem do servidor) para a prévia ao vivo. */
  exemplos = signal<Record<string, string>>({});
  /** O rascunho como o paciente vai ler, enquanto se escreve. */
  previaForm = computed(() => this.preencher(this.corpo()));
  carregando = signal(true);
  erro = signal('');

  /** O formulário: novo (id nulo) ou a edição de um rascunho. */
  formularioAberto = signal(false);
  editandoId = signal<number | null>(null);
  nome = signal('');
  corpo = signal('');
  wabaId = signal<string | null>(null);
  salvando = signal(false);
  ocupadoId = signal<number | null>(null);
  confirmarExclusaoId = signal<number | null>(null);

  contasComNumero = computed(() => this.contas().filter(c => !c.semNumero));
  podeCriar = computed(() => this.contasComNumero().length > 0);
  ajudaVariaveis = computed(() => this.variaveis().map(v => `{{${v}}}`).join(', '));

  ngOnInit() { this.carregar(); }

  /** "pt_BR" é o código da Meta; a recepção lê o idioma. */
  idioma(codigo: string) { return ({ pt_BR: 'Português', en_US: 'Inglês', es: 'Espanhol' } as Record<string, string>)[codigo] ?? codigo; }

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
        this.erro.set(erroAo(e, 'carregar os templates'));
        this.carregando.set(false);
      }
    });
  }

  novo() {
    this.editandoId.set(null);
    this.nome.set('');
    this.corpo.set('');
    this.wabaId.set(this.escolherConta() ? null : this.contasComNumero()[0]?.wabaId ?? null);
    this.inicial = { nome: '', corpo: '' };
    this.formularioAberto.set(true);
  }

  editar(m: ModeloMensagem) {
    this.editandoId.set(m.id);
    this.nome.set(m.nome);
    this.corpo.set(m.corpo);
    this.inicial = { nome: m.nome, corpo: m.corpo };
    this.formularioAberto.set(true);
  }

  /** Nome e texto como o formulário abriu: Cancelar com algo diferente pergunta antes de descartar. */
  private inicial = { nome: '', corpo: '' };
  async cancelar() {
    const preenchido = this.nome() !== this.inicial.nome || this.corpo() !== this.inicial.corpo;
    if (preenchido && !await this.dialogo.confirmar({ ...PERGUNTA_DESCARTAR, titulo: 'Descartar este modelo?',
      texto: 'O nome e o texto do modelo ainda não foram salvos e serão perdidos.' })) return;
    this.formularioAberto.set(false);
  }

  salvar() {
    if (this.salvando()) return;
    const dados = { nome: this.nome(), corpo: this.corpo(), wabaId: this.wabaId() };
    const id = this.editandoId();
    this.salvando.set(true);
    const pedido: Observable<unknown> = id ? this.servico.editar(id, dados) : this.servico.criar(dados);
    pedido.subscribe({
      next: () => {
        this.salvando.set(false);
        this.formularioAberto.set(false);
        this.toast.sucesso(id ? 'Rascunho salvo.' : 'Rascunho criado. Envie à Meta quando estiver pronto.');
        this.carregar();
      },
      error: (e: unknown) => {
        this.salvando.set(false);
        this.toast.erro(erroAo(e, id ? 'salvar o template' : 'criar o template'));
      }
    });
  }

  submeter(m: ModeloMensagem) {
    this.ocupadoId.set(m.id);
    this.servico.submeter(m.id).subscribe({
      next: r => {
        this.ocupadoId.set(null);
        this.toast.sucesso(r.status === 'aprovado' ? 'A Meta aprovou o template.' : 'Enviado à Meta. A revisão costuma levar minutos.');
        this.carregar();
      },
      error: e => { this.ocupadoId.set(null); this.toast.erro(erroAo(e, 'enviar o template à Meta')); }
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
    this.erroTeste.set('');
    this.testandoId.set(this.testandoId() === m.id ? null : m.id);
    if (this.testandoId()) setTimeout(() => (document.getElementById(`teste-${m.id}`) as HTMLInputElement | null)?.focus());
  }
  digitarNumeroTeste(v: string) { this.erroTeste.set(''); this.numeroTeste.set(mascaraTelefone(v)); }
  enviarTeste(m: ModeloMensagem) {
    const aviso = avisoTelefone(this.numeroTeste()) || (this.numeroTeste() ? '' : 'Digite o celular que vai receber o teste.');
    if (aviso) { this.erroTeste.set(aviso); (document.getElementById(`teste-${m.id}`) as HTMLElement | null)?.focus(); return; }
    this.enviandoTeste.set(true);
    this.servico.testar(m.id, this.numeroTeste()).subscribe({
      next: r => {
        this.enviandoTeste.set(false); this.testandoId.set(null);
        localStorage.setItem(CHAVE_NUMERO_TESTE, this.numeroTeste());
        this.toast.sucesso(`Teste enviado para ${r.para}. Confira no WhatsApp.`);
      },
      error: e => { this.enviandoTeste.set(false); this.erroTeste.set(erroAo(e, 'enviar o teste')); }
    });
  }

  /** Apagar só chega aqui pela confirmação na linha (`.confirmar`). */
  excluir(m: ModeloMensagem) {
    this.confirmarExclusaoId.set(null);
    this.ocupadoId.set(m.id);
    this.servico.excluir(m.id).subscribe({
      next: () => { this.ocupadoId.set(null); this.toast.sucesso('Template apagado.'); this.carregar(); },
      error: e => { this.ocupadoId.set(null); this.toast.erro(erroAo(e, 'apagar o template')); }
    });
  }
}
