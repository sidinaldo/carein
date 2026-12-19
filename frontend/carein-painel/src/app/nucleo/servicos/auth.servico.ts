import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { API } from '../api-base';
import { Gesto, RespostaToken, UsuarioLogado } from '../modelos';

export const CHAVE_TOKEN = 'carein.token';
export const CHAVE_USUARIO = 'carein.usuario';

/** A sessão do painel: o token e quem entrou. Quem pode o quê é decidido pela API em cada rota;
 *  aqui a lista de gestos que o SERVIDOR mandou (`permissoes`) só escolhe o que DESENHAR. A tela
 *  pergunta "posso agendar?", nunca "sou dono?" — e sem a lista, não pode nada (sem fallback). */
@Injectable({ providedIn: 'root' })
export class AuthServico {
  private http = inject(HttpClient);
  private router = inject(Router);

  readonly usuario = signal<UsuarioLogado | null>(this.usuarioSalvo());
  readonly autenticado = computed(() => this.usuario() !== null);
  private readonly gestos = computed(() => new Set(this.usuario()?.permissoes ?? []));
  pode(gesto: Gesto): boolean { return this.gestos().has(gesto); }

  /** Quem vê a caixa de conversas. */
  readonly atende = computed(() => this.gestos().has('atender_conversas'));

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
    // Rascunhos de resposta (texto de paciente) não sobrevivem à saída.
    try { sessionStorage.removeItem('carein.rascunhos'); } catch { }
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
