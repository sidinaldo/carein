import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { API } from '../api-base';
import {
  ConexaoPelaMeta, Conexoes, EventoConexao, NovaConexao, QrCode, StatusConexao, TesteConexao
} from '../modelos';

/** Os números de WhatsApp da clínica (`api/conexoes`, só o dono). */
@Injectable({ providedIn: 'root' })
export class ConexaoServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/conexoes`;

  /** Se o item "Templates" do menu aparece. Vem da última lista que o servidor mandou; antes dela,
   *  não aparece (item que surge depois não pisca). */
  readonly templatesVisiveis = signal(false);
  /** Nenhum número conectado na última leitura: o Início avisa. Nulo enquanto não leu. */
  readonly semNumero = signal<boolean | null>(null);

  private guardar(r: Conexoes) {
    this.templatesVisiveis.set(r.templatesVisiveis);
    this.semNumero.set(!(r.itens ?? []).some(c => c.status === 'conectado' && !c.problema));
  }

  listar(): Observable<Conexoes> {
    return this.http.get<Conexoes>(this.base).pipe(tap(r => this.guardar(r)));
  }

  /** A mesma lista, depois de o servidor conferir cada número no provedor. Uma vez, ao abrir. */
  conferir(): Observable<Conexoes> {
    return this.http.post<Conexoes>(`${this.base}/conferir`, {})
      .pipe(tap(r => this.guardar(r)));
  }

  criar(nova: NovaConexao): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(this.base, nova);
  }

  /** Só o nome. O canal não tem rota de edição: escolhido na criação, não troca. */
  renomear(id: number, nome: string): Observable<void> {
    return this.http.put<void>(`${this.base}/${id}`, { nome });
  }

  remover(id: number): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}`);
  }

  /** Estado ao vivo no provedor. A tela consulta a cada 3s só enquanto o QR está na frente. */
  status(id: number): Observable<StatusConexao> {
    return this.http.get<StatusConexao>(`${this.base}/${id}/status`);
  }

  conectar(id: number): Observable<QrCode> {
    return this.http.post<QrCode>(`${this.base}/${id}/conectar`, {});
  }

  parear(id: number, numero: string): Observable<QrCode> {
    return this.http.post<QrCode>(`${this.base}/${id}/parear`, { numero });
  }

  desconectar(id: number): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/desconectar`, {});
  }

  reconhecerTroca(id: number): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/reconhecer-troca`, {});
  }

  eventos(id: number): Observable<EventoConexao[]> {
    return this.http.get<EventoConexao[]>(`${this.base}/${id}/eventos`);
  }

  /** "Entendi": os avisos do número ficam lidos, e a faixa some (aqui e na visão do operador). */
  marcarEventosLidos(id: number): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/eventos/lidos`, {});
  }

  /** Vazio (null) mantém o que está guardado: a tela nunca recebe o valor. */
  atualizarCredenciais(id: number, accessToken: string | null, appSecret: string | null): Observable<void> {
    return this.http.put<void>(`${this.base}/${id}/credenciais`, { accessToken, appSecret });
  }

  testar(id: number): Observable<TesteConexao> {
    return this.http.post<TesteConexao>(`${this.base}/${id}/testar`, {});
  }

  /** O código da janela da Meta vale 30 segundos e uma vez só: quem chama manda na hora e nunca
   *  repete sozinho. */
  conectarPelaMeta(dados: ConexaoPelaMeta): Observable<{ id: number }> {
    return this.http.post<{ id: number }>(`${this.base}/meta`, dados);
  }

  reconectarPelaMeta(id: number, dados: { codigo: string; wabaId: string; phoneNumberId: string | null }): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/meta`, dados);
  }
}
