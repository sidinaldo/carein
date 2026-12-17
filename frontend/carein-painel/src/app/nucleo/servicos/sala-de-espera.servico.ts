import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { SalaDeEspera } from '../modelos';

/** A sala de espera de hoje (`api/sala-de-espera`). Os gestos ficam em ConsultasServico. */
@Injectable({ providedIn: 'root' })
export class SalaDeEsperaServico {
  private http = inject(HttpClient);

  obter(profissionalId?: number | null): Observable<SalaDeEspera> {
    const params: Record<string, number> = {};
    if (profissionalId) params['profissionalId'] = profissionalId;
    return this.http.get<SalaDeEspera>(`${API}/sala-de-espera`, { params });
  }
}
