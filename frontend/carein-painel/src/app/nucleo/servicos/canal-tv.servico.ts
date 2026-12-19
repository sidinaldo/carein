import { Injectable } from '@angular/core';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { API } from '../api-base';

/** O que a TV ouve do canal ao vivo. */
export interface EventosCanalTv {
  /** A sala de espera mudou: releia. Sem dado nenhum. */
  mudou: () => void;
  /** O painel foi revogado (ou o token não vale): releia para a tela confirmar e esvaziar. */
  desligado: () => void;
  /** Conectado ou não: sem conexão, a TV relê mais vezes por conta própria. */
  conectado: (sim: boolean) => void;
}

/** O CANAL AO VIVO DA TV: SignalR anônimo em /hub/tv. O token do painel vai no CORPO de `Entrar`,
 *  nunca na URL (nada de accessTokenFactory: no WebSocket ele iria para a query string). Reconecta
 *  sozinho; a cada (re)conexão entra de novo e pede uma releitura, porque o que mudou durante a queda
 *  não foi avisado. Devolve a função que fecha o canal. */
@Injectable({ providedIn: 'root' })
export class CanalTvServico {
  abrir(token: string, ev: EventosCanalTv): () => void {
    let fechado = false;
    const c: HubConnection = new HubConnectionBuilder()
      .withUrl(API.replace(/\/api\/?$/, '') + '/hub/tv', { withCredentials: false })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000, 60000])
      .configureLogging(LogLevel.Warning)
      .build();
    c.on('tv', () => ev.mudou());
    c.on('desligado', () => { ev.conectado(false); ev.desligado(); fechar(); });
    c.onreconnecting(() => ev.conectado(false));
    c.onreconnected(() => entrar());
    c.onclose(() => ev.conectado(false));

    const entrar = () => c.invoke<boolean>('Entrar', token).then(
      ok => {
        if (ok) { ev.conectado(true); ev.mudou(); }
        else { ev.conectado(false); ev.desligado(); fechar(); }
      },
      () => ev.conectado(false));

    const conectar = (espera: number) => c.start().then(
      () => entrar(),
      () => {
        if (fechado) return;
        setTimeout(() => { if (!fechado && c.state === HubConnectionState.Disconnected) conectar(Math.min(espera * 2, 60000)); }, espera);
      });

    const fechar = () => { if (fechado) return; fechado = true; c.stop().catch(() => { }); };
    conectar(2000);
    return fechar;
  }
}
