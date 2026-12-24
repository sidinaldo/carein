import { Component, HostListener, computed, inject, input, output } from '@angular/core';
import { CanDeactivateFn } from '@angular/router';
import { AuthServico } from '../servicos/auth.servico';
import { DialogoServico } from './dialogo';

/** ===================== O SISTEMA DE FORMULÁRIOS =====================
 *  Pedido do Muse (19/12), vale para TODAS as telas:
 *   • grade de 2 colunas no desktop (`.form-grade`), 1 no celular; `.campo.inteiro` ocupa a linha;
 *     `.campo.curto`/`.campo.medio` dão ao campo a largura do conteúdo (telefone não ocupa 600 px);
 *   • Salvar fixo e visível na seção (`app-acoes-formulario`, grudado embaixo), SÓ ATIVO quando algo
 *     mudou, com o estado escrito ao lado ("Alterações não salvas" / "Salvo às 14:32");
 *   • sair com alteração não salva pergunta antes (guarda da rota + fechar/recarregar a aba);
 *   • placeholder em itálico e mais claro: nunca parece valor preenchido.
 *  ===================================================================== */

/** Compara o formulário com o que veio do servidor (valores simples: texto, número, booleano, lista). */
export function mudou<T>(atual: T | null, original: T | null): boolean {
  if (atual === null || original === null) return false;
  return JSON.stringify(atual) !== JSON.stringify(original);
}

/** A página que tem formulário e não quer perder o que foi digitado. */
export interface ComAlteracoes { temAlteracoes(): boolean; }

export const PERGUNTA_SAIR = {
  titulo: 'Sair sem salvar?',
  texto: 'As alterações deste formulário ainda não foram salvas e serão perdidas.',
  confirmar: 'Sair sem salvar',
  cancelar: 'Continuar editando',
  perigo: true
};

export const PERGUNTA_DESCARTAR = {
  ...PERGUNTA_SAIR,
  titulo: 'Descartar as alterações?',
  confirmar: 'Descartar'
};

/** `canDeactivate` das rotas com formulário: pergunta só quando há o que perder. */
export const guardaAlteracoes: CanDeactivateFn<ComAlteracoes> = c =>
  // Sessão encerrada: não há mais como salvar, e a pergunta deixaria os dados na tela.
  !inject(AuthServico).autenticado() || !c?.temAlteracoes?.() || inject(DialogoServico).confirmar(PERGUNTA_SAIR);

let totalDeRodapes = 0;

/** O rodapé fixo de toda seção com formulário: o estado e o Salvar (submit do form em volta). */
@Component({
  selector: 'app-acoes-formulario',
  host: { class: 'acoes-formulario', '[class.sujo]': 'sujo()' },
  template: `
    <span class="estado-form" role="status" aria-live="polite">
      @if (sujo()) {
        <span class="ponto-sujo" aria-hidden="true"></span> {{ textoSujo() }}
      } @else if (salvoEm()) {
        <svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m5 12 5 5L20 7" /></svg>
        Salvo às {{ salvoEm() }}
      } @else {
        <span class="fraco">{{ semMudanca() }}</span>
      }
    </span>
    @if (impedimento()) { <p class="motivo-desabilitado" [id]="idMotivo">Para {{ acao() }}: {{ impedimento() }}</p> }
    <span class="acoes-form-botoes">
      @if (sujo() && podeDescartar()) {
        <button type="button" class="btn-texto" [disabled]="salvando()" (click)="descartar.emit()">{{ textoDescartar() }}</button>
      } @else if (!sujo() && textoFechar()) {
        <button type="button" class="btn btn-neutro" (click)="fechar.emit()">{{ textoFechar() }}</button>
      }
      <button type="submit" class="btn" [disabled]="!sujo() || salvando() || !!impedimento()" [attr.aria-describedby]="impedimento() ? idMotivo : null">{{ salvando() ? 'Salvando…' : textoSalvar() }}</button>
    </span>
  `
})
export class AcoesFormulario {
  sujo = input(false);
  salvando = input(false);
  /** "14:32" depois de salvar nesta visita. */
  salvoEm = input<string | null>(null);
  textoSalvar = input('Salvar');
  textoDescartar = input('Descartar alterações');
  /** Sem mudança, o botão secundário (ex.: "Fechar"); vazio = não aparece. */
  textoFechar = input('');
  semMudanca = input('Nada alterado');
  /** O que ainda não foi gravado, quando não é uma alteração (ex.: "Clínica ainda não criada"). */
  textoSujo = input('Alterações não salvas');
  podeDescartar = input(true);
  /** O que falta para poder salvar (o `impedimento()` da validação): desabilita o botão e fica escrito. */
  impedimento = input('');
  protected acao = computed(() => this.textoSalvar().charAt(0).toLowerCase() + this.textoSalvar().slice(1));
  protected readonly idMotivo = `motivo-salvar-${++totalDeRodapes}`;
  descartar = output<void>();
  fechar = output<void>();

  /** Fechar ou recarregar a aba com alteração: o navegador pergunta (o texto é dele). */
  @HostListener('window:beforeunload', ['$event'])
  aoSairDaAba(e: BeforeUnloadEvent) {
    if (this.sujo()) e.preventDefault();
  }
}

/** "14:32", a hora local agora. */
export function horaAgora() {
  const d = new Date();
  return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
}
