import { Component, Directive, ElementRef, OnInit, computed, inject, input, signal } from '@angular/core';

/** ===================== A VALIDAÇÃO DOS FORMULÁRIOS =====================
 *  Um padrão só, o da Grade, para todas as telas:
 *   • o erro aparece junto do campo quando a pessoa SAI dele, e diz o que fazer;
 *   • voltar a digitar apaga o erro; sair de novo confere outra vez;
 *   • enquanto houver campo obrigatório vazio ou inválido o botão principal fica desabilitado, com o
 *     motivo escrito perto dele (`impedimento()`): ninguém precisa adivinhar;
 *   • o leitor de tela ouve o erro (role="alert") e o campo fica ligado a ele.
 *  Quem decide continua sendo o servidor: aqui só se evita a ida e volta.
 *
 *  Uso:  v = new Validacao(() => ({ nome: this.nome().trim() ? '' : 'Informe o nome.' }));
 *        <input id="nome" [valida]="v" campo="nome" …>  <app-erro-campo [de]="v" campo="nome" />
 *  ===================================================================== */
export class Validacao<K extends string = string> {
  private static total = 0;
  private readonly prefixo = `erro-${++Validacao.total}`;
  private readonly tocados = signal<ReadonlySet<K>>(new Set());
  /** A recusa do servidor sobre um campo: some quando a pessoa volta a digitar nele. */
  private readonly doServidor = signal<Partial<Record<K, string>>>({});

  /** Só os campos com problema, na ordem em que a regra os lista. */
  private readonly erros;
  readonly invalido;
  /** O primeiro problema, para escrever perto do botão desabilitado ('' = tudo certo). */
  readonly impedimento;

  constructor(regras: () => Partial<Record<K, string>>) {
    this.erros = computed(() => Object.fromEntries(Object.entries(regras()).filter(([, m]) => m)) as Partial<Record<K, string>>);
    this.impedimento = computed(() => (Object.values(this.erros())[0] as string | undefined) ?? '');
    this.invalido = computed(() => this.impedimento() !== '');
  }

  /** O que o campo mostra agora ('' = nada). */
  erro(k: K): string { return this.doServidor()[k] || (this.tocados().has(k) ? this.erros()[k] ?? '' : ''); }
  id(k: K) { return `${this.prefixo}-${k}`; }
  tocar(k: K) { if (!this.tocados().has(k)) this.tocados.update(t => new Set(t).add(k)); }
  digitar(k: K) {
    if (this.tocados().has(k)) this.tocados.update(t => { const n = new Set(t); n.delete(k); return n; });
    if (this.doServidor()[k]) this.doServidor.update(d => ({ ...d, [k]: undefined }));
  }
  recusar(k: K, mensagem: string) { this.doServidor.update(d => ({ ...d, [k]: mensagem })); }
  /** Antes de enviar: mostra todos os erros. Devolve se pode seguir. */
  conferir(): boolean {
    if (this.invalido()) this.tocados.set(new Set(Object.keys(this.erros()) as K[]));
    return !this.invalido();
  }
  /** Formulário que abre de novo começa sem erro. */
  limpar() { this.tocados.set(new Set()); this.doServidor.set({}); }
}

/** Liga o campo à validação. Vale no próprio `<input>` e em `app-campo-hora`/`app-campo-data`, que leem
 *  daqui o erro e a descrição. */
@Directive({
  selector: '[valida]',
  host: { '(focusout)': 'saiu($event)', '(input)': 'v().digitar(campo())', '(change)': 'v().digitar(campo())' }
})
export class Valida implements OnInit {
  v = input.required<Validacao<any>>({ alias: 'valida' });
  campo = input.required<string>();
  private el: HTMLElement = inject(ElementRef).nativeElement;
  readonly temErro = computed(() => !!this.v().erro(this.campo()));
  readonly descricao = computed(() => [this.temErro() ? this.v().id(this.campo()) : '', this.ajuda()].filter(Boolean).join(' ') || null);
  /** A dica que o campo já tinha continua sendo lida, depois do erro. */
  private readonly ajuda = signal('');

  ngOnInit() { this.ajuda.set(this.el.getAttribute('aria-describedby') ?? ''); }
  /** Sair para dentro do mesmo campo (o botão do calendário) não é sair. */
  saiu(e: FocusEvent) { if (!this.el.contains(e.relatedTarget as Node | null)) this.v().tocar(this.campo()); }
}

/** Nos campos nativos, os atributos vão no próprio elemento. */
@Directive({
  selector: 'input[valida], select[valida], textarea[valida]',
  host: { '[attr.aria-invalid]': 'de.temErro() ? "true" : null', '[attr.aria-describedby]': 'de.descricao()' }
})
export class ValidaNativo { protected de = inject(Valida, { self: true }); }

@Component({
  selector: 'app-erro-campo',
  template: `@if (de().erro(campo()); as m) { <p class="erro-campo" role="alert" [id]="de().id(campo())">{{ m }}</p> }`
})
export class ErroCampo {
  de = input.required<Validacao<any>>();
  campo = input.required<string>();
}

/** O que toda tela com formulário importa. */
export const VALIDACAO = [Valida, ValidaNativo, ErroCampo] as const;
