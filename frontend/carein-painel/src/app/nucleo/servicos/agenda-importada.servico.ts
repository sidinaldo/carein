import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { AgendaImportada, AgendaParaConferir, ConferenciaDeAgenda, EfeitoNaAgenda, LembretesLiberados, PedidoDeAgenda, TelaDeAgenda } from '../modelos';

/** Importar a agenda já marcada. Ler e conferir não gravam; os lembretes só valem depois de liberar. */
@Injectable({ providedIn: 'root' })
export class AgendaImportadaServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/agenda-importada`;

  tela(): Observable<TelaDeAgenda> { return this.http.get<TelaDeAgenda>(this.base); }
  ler(origem: File | string, ddd: string): Observable<ConferenciaDeAgenda> {
    const f = new FormData();
    if (typeof origem === 'string') f.append('texto', origem); else f.append('arquivo', origem, origem.name);
    if (ddd) f.append('dddPadrao', ddd);
    return this.http.post<ConferenciaDeAgenda>(`${this.base}/ler`, f);
  }
  conferir(p: PedidoDeAgenda): Observable<ConferenciaDeAgenda> { return this.http.post<ConferenciaDeAgenda>(`${this.base}/conferir`, p); }
  importar(p: PedidoDeAgenda): Observable<AgendaImportada> { return this.http.post<AgendaImportada>(`${this.base}/importar`, p); }
  paraConferir(id: number): Observable<AgendaParaConferir> { return this.http.get<AgendaParaConferir>(`${this.base}/importacoes/${id}`); }
  liberar(id: number): Observable<LembretesLiberados> { return this.http.post<LembretesLiberados>(`${this.base}/importacoes/${id}/liberar`, null); }
  efeito(id: number): Observable<EfeitoNaAgenda> { return this.http.get<EfeitoNaAgenda>(`${this.base}/importacoes/${id}/desfazer`); }
  desfazer(id: number): Observable<EfeitoNaAgenda> { return this.http.post<EfeitoNaAgenda>(`${this.base}/importacoes/${id}/desfazer`, null); }
}
