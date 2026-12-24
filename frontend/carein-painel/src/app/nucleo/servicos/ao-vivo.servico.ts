import { Injectable, inject, signal } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { Subject } from 'rxjs';
import { API } from '../api-base';
import { AuthServico } from './auth.servico';

/** O CANAL AO VIVO (Fase 2, bloco 7): o SignalR no lugar do polling de 15 s.
 *
 *  O servidor só avisa "a agenda do profissional X mudou" ou "as conversas mudaram" — sem dado
 *  nenhum. Quem escuta relê pela API. Ao reconectar, `reconectou$` dispara para cada tela reler
 *  tudo, porque o que mudou durante a queda não foi avisado. */
@Injectable({ providedIn: 'root' })
export class AoVivoServico {
  private auth = inject(AuthServico);
  private conexao: HubConnection | null = null;

  /** profissionalId, ou null = vários (bloqueio da clínica, feriado). */
  readonly agenda$ = new Subject<number | null>();
  readonly conversas$ = new Subject<void>();
  readonly reconectou$ = new Subject<void>();
  readonly conectado = signal(false);

  iniciar() {
    if (this.conexao) return;
    const url = API.replace(/\/api\/?$/, '') + '/hub/clinica';
    const c = new HubConnectionBuilder()
      // Sem cookie: o token vai no cabeçalho (e, no WebSocket, na query string — o servidor aceita só em /hub).
      .withUrl(url, { accessTokenFactory: () => this.auth.token ?? '', withCredentials: false })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000, 60000])
      .configureLogging(LogLevel.Warning)
      .build();
    c.on('agenda', (p: { profissionalId: number | null }) => this.agenda$.next(p?.profissionalId ?? null));
    c.on('conversas', () => this.conversas$.next());
    // O servidor corta a conexão quando a sessão acaba: pergunta na hora se ela ainda vale. Se não vale, o
    // 401 leva ao login; se foi só a rede, nada muda.
    const conferir = () => { if (this.conexao === c && this.auth.autenticado()) this.auth.atualizar().subscribe({ error: () => { } }); };
    c.onreconnecting(() => { this.conectado.set(false); conferir(); });
    c.onreconnected(() => { this.conectado.set(true); this.reconectou$.next(); });
    c.onclose(() => {
      this.conectado.set(false);
      conferir();
      // O automático desiste depois da última espera (API fora por uns 2 min): recomeça do zero, senão
      // a tela ficaria sem aviso nenhum até alguém recarregar. `parar()` zera a conexão antes de fechar.
      if (this.conexao === c) setTimeout(() => { if (this.conexao === c) this.conectar(c); }, 5000);
    });
    this.conexao = c;
    this.conectar(c);
  }

  /** Primeira conexão: se o servidor não responde, tenta de novo (o automático só vale depois de
   *  conectado uma vez). */
  private conectar(c: HubConnection, espera = 2000) {
    c.start().then(
      () => { this.conectado.set(true); this.reconectou$.next(); },
      () => {
        if (this.conexao !== c) return;
        setTimeout(() => { if (this.conexao === c && c.state === HubConnectionState.Disconnected) this.conectar(c, Math.min(espera * 2, 60000)); }, espera);
      });
  }

  parar() {
    const c = this.conexao;
    this.conexao = null;
    this.conectado.set(false);
    c?.stop().catch(() => { });
  }
}
