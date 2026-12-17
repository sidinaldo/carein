import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { FilaDoDia, MetricasPainel } from '../modelos';

/** O painel da recepção (`api/painel`): a situação de cada consulta e as métricas vêm decididas. */
@Injectable({ providedIn: 'root' })
export class PainelServico {
  private http = inject(HttpClient);

  filaDoDia(data: string): Observable<FilaDoDia> { return this.http.get<FilaDoDia>(`${API}/painel/fila-do-dia`, { params: { data } }); }
  metricas(de: string, ate: string): Observable<MetricasPainel> {
    return this.http.get<MetricasPainel>(`${API}/painel/metricas`, { params: { de, ate } });
  }
}
