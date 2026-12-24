import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { erroAo } from '../../nucleo/erros';

const TAMANHO_MINIMO = 10;

/** A conta de quem está logado: trocar a própria senha. A troca encerra a sessão no servidor, e a
 *  pessoa entra de novo com a senha nova. */
@Component({
  selector: 'app-minha-conta',
  imports: [FormsModule, VALIDACAO],
  templateUrl: './minha-conta.html'
})
export class MinhaConta {
  auth = inject(AuthServico);
  readonly minimo = TAMANHO_MINIMO;

  atual = signal('');
  nova = signal('');
  repetir = signal('');
  salvando = signal(false);
  erro = signal('');

  v = new Validacao<'atual' | 'nova' | 'repetir'>(() => ({
    atual: this.atual() ? '' : 'Informe a senha atual.',
    nova: this.nova().length < TAMANHO_MINIMO ? `A nova senha precisa de ao menos ${TAMANHO_MINIMO} caracteres.`
      : this.nova() === this.atual() ? 'A nova senha precisa ser diferente da atual.' : '',
    repetir: this.repetir() === this.nova() ? '' : 'Repita a nova senha igual.'
  }));

  trocar() {
    if (this.salvando() || !this.v.conferir()) return;
    this.salvando.set(true);
    this.erro.set('');
    this.auth.trocarSenha(this.atual(), this.nova()).subscribe({
      error: e => {
        this.salvando.set(false);
        const msg = erroAo(e, 'trocar a senha');
        if (/senha atual/i.test(msg)) this.v.recusar('atual', msg); else this.erro.set(msg);
      }
    });
  }
}
