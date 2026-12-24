import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import {
  AplicacaoDaSemana, AplicacaoDoModelo, ConferenciaDoModelo, ConferenciaQuemAtende, ConsultaDeTeste, GuiaDaImplantacao, LinhaQuemAtende, ModeloAplicado,
  QuemAtendeGravado, SemanaAplicada, SemanaSugerida
} from '../modelos';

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

  guia(): Observable<GuiaDaImplantacao> { return this.http.get<GuiaDaImplantacao>(`${this.base}/guia`); }

  /** Lê e confere, sem gravar. */
  ler(origem: File | string): Observable<ConferenciaQuemAtende> {
    const f = new FormData();
    if (typeof origem === 'string') f.append('texto', origem); else f.append('arquivo', origem, origem.name);
    return this.http.post<ConferenciaQuemAtende>(`${this.base}/quem-atende/ler`, f);
  }
  conferir(linhas: LinhaQuemAtende[]): Observable<ConferenciaQuemAtende> { return this.http.post<ConferenciaQuemAtende>(`${this.base}/quem-atende/conferir`, { linhas }); }
  gravar(linhas: LinhaQuemAtende[]): Observable<QuemAtendeGravado> { return this.http.post<QuemAtendeGravado>(`${this.base}/quem-atende`, { linhas }); }

  semana(): Observable<SemanaSugerida> { return this.http.get<SemanaSugerida>(`${this.base}/semana`); }
  aplicarSemana(s: AplicacaoDaSemana): Observable<SemanaAplicada> { return this.http.put<SemanaAplicada>(`${this.base}/semana`, s); }

  marcarTeste(t: { telefone: string; profissionalId: number | null; enviarLembrete: boolean }): Observable<ConsultaDeTeste> {
    return this.http.post<ConsultaDeTeste>(`${this.base}/teste`, t);
  }
  apagarTeste(): Observable<void> { return this.http.delete<void>(`${this.base}/teste`); }
}
