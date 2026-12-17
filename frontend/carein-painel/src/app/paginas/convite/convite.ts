import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { EquipeServico, NOMES_PAPEIS } from '../../nucleo/servicos/equipe.servico';
import { ConviteParaAceitar } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';

/** O ACEITE DO CONVITE: público. O token vem no fragmento da URL (`/convite#...`), que o navegador
 *  não manda a servidor nenhum; daqui ele vai só no corpo do POST. A pessoa escolhe a senha e entra
 *  pelo login normal. */
@Component({
  selector: 'app-aceitar-convite',
  imports: [FormsModule, RouterLink],
  templateUrl: './convite.html',
  styleUrl: '../login/login.css'
})
export class AceitarConvite implements OnInit {
  private servico = inject(EquipeServico);
  readonly papeis = NOMES_PAPEIS;

  private token = '';
  convite = signal<ConviteParaAceitar | null>(null);
  erro = signal('');
  carregando = signal(true);
  senha = signal('');
  repetir = signal('');
  ocupado = signal(false);
  pronto = signal(false);

  ngOnInit() {
    this.token = decodeURIComponent(location.hash.replace(/^#/, ''));
    // Tira o token da barra de endereço (e do histórico) assim que ele foi lido.
    history.replaceState(null, '', location.pathname);
    if (!this.token) { this.erro.set('Link de convite incompleto. Peça um novo a quem convidou.'); this.carregando.set(false); return; }
    this.servico.consultarConvite(this.token).subscribe({
      next: c => { this.convite.set(c); this.carregando.set(false); },
      error: e => { this.erro.set(erroAo(e, 'abrir o convite')); this.carregando.set(false); }
    });
  }

  aceitar() {
    if (this.senha() !== this.repetir()) { this.erro.set('As duas senhas não são iguais.'); return; }
    this.erro.set('');
    this.ocupado.set(true);
    this.servico.aceitarConvite(this.token, this.senha()).subscribe({
      next: () => { this.pronto.set(true); this.ocupado.set(false); },
      error: e => { this.erro.set(erroAo(e, 'criar a senha')); this.ocupado.set(false); }
    });
  }
}
