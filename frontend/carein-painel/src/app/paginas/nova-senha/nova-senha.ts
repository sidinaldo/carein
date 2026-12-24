import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { EquipeServico } from '../../nucleo/servicos/equipe.servico';
import { NovaSenhaParaCriar } from '../../nucleo/modelos';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { erroAo } from '../../nucleo/erros';

const TAMANHO_MINIMO = 10;

/** O LINK DE NOVA SENHA que o dono (ou o operador, para um dono) gerou: público. O token vem no fragmento (`/nova-senha#...`), que o
 *  navegador não manda a servidor nenhum; daqui ele vai só no corpo do POST. */
@Component({
  selector: 'app-nova-senha',
  imports: [FormsModule, RouterLink, VALIDACAO],
  templateUrl: './nova-senha.html'
})
export class NovaSenha implements OnInit {
  private servico = inject(EquipeServico);
  readonly minimo = TAMANHO_MINIMO;

  private token = '';
  pessoa = signal<NovaSenhaParaCriar | null>(null);
  carregando = signal(true);
  erro = signal('');
  senha = signal('');
  repetir = signal('');
  ocupado = signal(false);
  pronto = signal(false);

  v = new Validacao<'senha' | 'repetir'>(() => ({
    senha: this.senha().length < TAMANHO_MINIMO ? `A senha precisa de ao menos ${TAMANHO_MINIMO} caracteres.` : '',
    repetir: this.repetir() === this.senha() ? '' : 'Repita a senha igual.'
  }));

  ngOnInit() {
    this.token = decodeURIComponent(location.hash.replace(/^#/, ''));
    // Tira o token da barra de endereço (e do histórico) assim que ele foi lido.
    history.replaceState(null, '', location.pathname);
    if (!this.token) { this.erro.set('Link incompleto. Peça um novo a quem enviou.'); this.carregando.set(false); return; }
    this.servico.consultarNovaSenha(this.token).subscribe({
      next: p => { this.pessoa.set(p); this.carregando.set(false); },
      error: e => { this.erro.set(erroAo(e, 'abrir o link')); this.carregando.set(false); }
    });
  }

  criar() {
    if (this.ocupado() || !this.v.conferir()) return;
    this.erro.set('');
    this.ocupado.set(true);
    this.servico.criarNovaSenha(this.token, this.senha()).subscribe({
      next: () => { this.pronto.set(true); this.ocupado.set(false); },
      error: e => { this.erro.set(erroAo(e, 'criar a senha')); this.ocupado.set(false); }
    });
  }
}
