import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { erroAo } from '../../nucleo/erros';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  templateUrl: './login.html',
  styleUrl: './login.css'
})
export class Login {
  private auth = inject(AuthServico);
  private router = inject(Router);

  // CAMPOS VAZIOS: nada de e-mail ou senha de teste pré-preenchidos, nem "só em dev".
  email = signal('');
  senha = signal('');
  erro = signal('');
  ocupado = signal(false);

  entrar() {
    this.erro.set('');
    this.ocupado.set(true);
    this.auth.entrar(this.email(), this.senha()).subscribe({
      next: () => this.router.navigateByUrl(this.auth.pode('gerenciar_conexoes') ? '/conexoes' : '/inicio'),
      error: e => {
        // A resposta do servidor é genérica (não revela se o e-mail existe), e o 429 do rate limit
        // e o bloqueio por tentativas também chegam com a frase dele.
        this.erro.set(erroAo(e, 'entrar'));
        this.ocupado.set(false);
      }
    });
  }
}
