import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { Observable, tap } from 'rxjs';
import { API } from '../api-base';
import { Gesto, RespostaToken, UsuarioLogado } from '../modelos';

export const CHAVE_TOKEN = 'carein.token';
export const CHAVE_USUARIO = 'carein.usuario';
/** Por que a sessão acabou, para a tela de login dizer. Vale até o próximo login (sobrevive ao F5). */
export const CHAVE_AVISO = 'carein.aviso-sessao';

/** A sessão do painel: o token e quem entrou. Quem pode o quê é decidido pela API em cada rota;
 *  aqui a lista de gestos que o SERVIDOR mandou (`permissoes`) só escolhe o que DESENHAR. A tela
 *  pergunta "posso agendar?", nunca "sou dono?" — e sem a lista, não pode nada (sem fallback). */
@Injectable({ providedIn: 'root' })
export class AuthServico {
  private http = inject(HttpClient);
  private router = inject(Router);

  readonly usuario = signal<UsuarioLogado | null>(this.usuarioSalvo());
  readonly avisoDeSaida = signal(localStorage.getItem(CHAVE_AVISO) ?? '');

  constructor() {
    // As abas do mesmo navegador dividem a sessão: quando uma cai (ou sai), as outras caem junto.
    addEventListener('storage', e => {
      if (e.key !== CHAVE_TOKEN || e.newValue || !this.usuario()) return;
      this.avisoDeSaida.set(localStorage.getItem(CHAVE_AVISO) ?? '');
      this.limpar();
      this.router.navigate(['/entrar']);
    });
  }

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
    const token = this.token;
    // Resposta que chega depois de sair não pode trazer a pessoa de volta para a tela.
    return this.http.get<UsuarioLogado>(`${API}/auth/eu`).pipe(tap(u => { if (this.token === token) this.guardar(u); }));
  }

  private aplicarLogin(r: RespostaToken): void {
    localStorage.removeItem(CHAVE_AVISO);
    this.avisoDeSaida.set('');
    localStorage.setItem(CHAVE_TOKEN, r.token);
    this.guardar(r.usuario);
  }

  private guardar(u: UsuarioLogado): void {
    localStorage.setItem(CHAVE_USUARIO, JSON.stringify(u));
    this.usuario.set(u);
  }

  /** Sair: a tela pergunta antes se houver algo por salvar; confirmado, o servidor encerra a sessão. */
  async sair(): Promise<void> {
    if (await this.router.navigate(['/entrar']) === false) return;
    // O pedido leva o token no momento do envio. Sem internet, ao menos este navegador esquece a sessão.
    if (this.token) this.http.post(`${API}/auth/sair`, {}).subscribe({ error: () => { } });
    this.limpar();
  }

  trocarSenha(senhaAtual: string, novaSenha: string): Observable<unknown> {
    return this.http.post(`${API}/auth/senha`, { senhaAtual, novaSenha }).pipe(
      tap(() => this.encerrar('Senha trocada. Entre com a nova senha.')));
  }

  /** A sessão acabou no servidor (401): apaga tudo deste navegador e leva ao login com o porquê. */
  encerrar(aviso: string): void {
    localStorage.setItem(CHAVE_AVISO, aviso); // antes do token: as outras abas leem ao ver o token sair
    this.avisoDeSaida.set(aviso);
    this.limpar();
    this.router.navigate(['/entrar'], { replaceUrl: true });
  }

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
