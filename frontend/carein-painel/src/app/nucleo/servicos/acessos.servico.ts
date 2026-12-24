import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { HistoricoDeAcessos } from '../modelos';

/** O histórico de acessos da clínica (`api/acessos`, para quem tem `ver_trilha`). */
@Injectable({ providedIn: 'root' })
export class AcessosServico {
  private http = inject(HttpClient);

  historico(pagina: number, usuarioId: number | null): Observable<HistoricoDeAcessos> {
    return this.http.get<HistoricoDeAcessos>(`${API}/acessos`, { params: { pagina, ...(usuarioId ? { usuarioId } : {}) } });
  }
}
