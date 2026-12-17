import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { PainelTv, PainelTvCriado, TelaTv } from '../modelos';

/** Painéis de TV: a gestão (dono) e a tela anônima. O token vai no CORPO, nunca na URL da API. */
@Injectable({ providedIn: 'root' })
export class TvServico {
  private http = inject(HttpClient);

  listar(): Observable<PainelTv[]> { return this.http.get<PainelTv[]>(`${API}/paineis-tv`); }
  criar(nome: string): Observable<PainelTvCriado> { return this.http.post<PainelTvCriado>(`${API}/paineis-tv`, { nome }); }
  revogar(id: number): Observable<void> { return this.http.delete<void>(`${API}/paineis-tv/${id}`); }
  chamadas(token: string): Observable<TelaTv> { return this.http.post<TelaTv>(`${API}/tv/chamadas`, { token }); }
}
