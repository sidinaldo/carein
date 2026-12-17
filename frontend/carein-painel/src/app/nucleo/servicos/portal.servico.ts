import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { HorariosPortal, MarcacaoPortal, PedidoPortal, PortalDaClinica, RemarcacaoPortal } from '../modelos';

/** O portal público (`api/portal/{slug}`): sem login. O interceptor não manda token para cá. */
@Injectable({ providedIn: 'root' })
export class PortalServico {
  private http = inject(HttpClient);
  private base(slug: string) { return `${API}/portal/${encodeURIComponent(slug)}`; }

  obter(slug: string): Observable<PortalDaClinica> { return this.http.get<PortalDaClinica>(this.base(slug)); }

  horarios(slug: string, de: string, ate: string, profissionalId: number | null, especialidadeId: number | null): Observable<HorariosPortal> {
    const params: Record<string, string | number> = { de, ate };
    if (profissionalId) params['profissionalId'] = profissionalId;
    if (especialidadeId) params['especialidadeId'] = especialidadeId;
    return this.http.get<HorariosPortal>(`${this.base(slug)}/horarios`, { params });
  }

  marcar(slug: string, p: PedidoPortal): Observable<MarcacaoPortal> { return this.http.post<MarcacaoPortal>(`${this.base(slug)}/marcar`, p); }

  /** O link de remarcação: o token vai no corpo (POST), nunca na URL. */
  lerRemarcacao(slug: string, token: string): Observable<RemarcacaoPortal> {
    return this.http.post<RemarcacaoPortal>(`${this.base(slug)}/remarcacao`, { token });
  }
  remarcar(slug: string, token: string, inicio: string): Observable<MarcacaoPortal> {
    return this.http.post<MarcacaoPortal>(`${this.base(slug)}/remarcacao/confirmar`, { token, inicio });
  }
}
