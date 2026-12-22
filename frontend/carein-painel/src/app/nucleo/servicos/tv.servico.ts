import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { LinkTv, PainelTv, PainelTvCriado, TelaTv } from '../modelos';

/** O endereço que a TV abre. O token vai no fragmento, que o navegador não manda a servidor nenhum. */
export const enderecoTv = (token: string) => `${location.origin}/tv#t=${token}`;

/** Painéis de TV: a gestão (dono) e a tela anônima. O token vai no CORPO, nunca na URL da API. */
@Injectable({ providedIn: 'root' })
export class TvServico {
  private http = inject(HttpClient);

  listar(): Observable<PainelTv[]> { return this.http.get<PainelTv[]>(`${API}/paineis-tv`); }
  criar(nome: string): Observable<PainelTvCriado> { return this.http.post<PainelTvCriado>(`${API}/paineis-tv`, { nome }); }
  /** Os endereços dos painéis ligados: quem vê a sala de espera pode abrir a TV. */
  links(): Observable<LinkTv[]> { return this.http.get<LinkTv[]>(`${API}/sala-de-espera/tvs`); }
  revogar(id: number): Observable<void> { return this.http.delete<void>(`${API}/paineis-tv/${id}`); }
  chamadas(token: string): Observable<TelaTv> { return this.http.post<TelaTv>(`${API}/tv/chamadas`, { token }); }
}
