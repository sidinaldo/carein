import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { AplicacaoDoModelo, ConferenciaDoModelo, ModeloAplicado } from '../modelos';

/** A implantação da própria clínica: o modelo do tipo dela contra o que já está cadastrado. */
@Injectable({ providedIn: 'root' })
export class ImplantacaoServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/implantacao`;

  /** Sem tipo, confere o que está salvo na clínica. */
  modelo(tipo: string | null = null, areas: string[] = []): Observable<ConferenciaDoModelo> {
    return this.http.get<ConferenciaDoModelo>(`${this.base}/modelo`, { params: tipo ? { tipo, areas } : {} });
  }
  aplicar(pedido: AplicacaoDoModelo): Observable<ModeloAplicado> { return this.http.put<ModeloAplicado>(`${this.base}/modelo`, pedido); }
}
