import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { API } from '../api-base';
import { RespostaToken, UsuarioLogado } from '../modelos';

export const CHAVE_TOKEN = 'carein.token';
export const CHAVE_USUARIO = 'carein.usuario';

/** A sessão do painel: o token e quem entrou. Quem pode o quê é decidido pela API em cada rota;
 *  o papel aqui só escolhe o que DESENHAR (o menu do dono), nunca libera ação. */
@Injectable({ providedIn: 'root' })
export class AuthServico {
  private http = inject(HttpClient);
  private router = inject(Router);

  readonly usuario = signal<UsuarioLogado | null>(this.usuarioSalvo());
  readonly autenticado = computed(() => this.usuario() !== null);
  readonly ehDono = computed(() => this.usuario()?.papel === 'dono');
  /** Dono e recepcionista: quem vê a caixa de conversas. */
  readonly atende = computed(() => ['dono', 'recepcionista'].includes(this.usuario()?.papel ?? ''));

  entrar(email: string, senha: string): Observable<RespostaToken> {
    return this.http.post<RespostaToken>(`${API}/auth/login`, { email, senha }).pipe(
      tap(r => this.aplicarLogin(r))
    );
  }

  /** Confere a sessão com o servidor (`api/auth/eu`) e atualiza o que a tela mostra — o estado
   *  do WhatsApp oficial muda pelo operador, sem novo login. */
  atualizar(): Observable<UsuarioLogado> {
    return this.http.get<UsuarioLogado>(`${API}/auth/eu`).pipe(tap(u => this.guardar(u)));
  }

  private aplicarLogin(r: RespostaToken): void {
    localStorage.setItem(CHAVE_TOKEN, r.token);
    this.guardar(r.usuario);
  }

  private guardar(u: UsuarioLogado): void {
    localStorage.setItem(CHAVE_USUARIO, JSON.stringify(u));
    this.usuario.set(u);
  }

  sair(): void {
    this.limpar();
    this.router.navigate(['/entrar']);
  }

  /** Chamado pelo interceptor quando a API devolve 401 (token expirado ou sessão revogada). */
  limpar(): void {
    localStorage.removeItem(CHAVE_TOKEN);
    localStorage.removeItem(CHAVE_USUARIO);
    this.usuario.set(null);
  }

  get token(): string | null {
    return localStorage.getItem(CHAVE_TOKEN);
  }

  private usuarioSalvo(): UsuarioLogado | null {
    const bruto = localStorage.getItem(CHAVE_USUARIO);
    if (!bruto) return null;
    try { return JSON.parse(bruto); } catch { return null; }
  }
}
