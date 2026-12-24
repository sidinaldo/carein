import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { EscopoDaFila, FilaDoDia, MetricasPainel } from '../modelos';

/** O painel da recepção (`api/painel`): a situação de cada consulta e as métricas vêm decididas. */
@Injectable({ providedIn: 'root' })
export class PainelServico {
  private http = inject(HttpClient);

  /** Sem escopo, o servidor escolhe: as próprias para o médico, a clínica para os outros. */
  filaDoDia(data: string, escopo: EscopoDaFila | null = null): Observable<FilaDoDia> {
    return this.http.get<FilaDoDia>(`${API}/painel/fila-do-dia`, { params: escopo ? { data, escopo } : { data } });
  }
  metricas(de: string, ate: string): Observable<MetricasPainel> {
    return this.http.get<MetricasPainel>(`${API}/painel/metricas`, { params: { de, ate } });
  }
}
