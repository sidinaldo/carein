import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { AlteracaoListaEspera, ConfiguracaoListaEspera, EntradaLista, ListaEspera, NovaEntradaLista, VagaDaConsulta, VagaLista } from '../modelos';

/** A lista de espera (`api/lista-espera`): ver, incluir, tirar e oferecer é de quem agenda; a
 *  configuração, de quem configura a clínica. A fila, o prazo e quem combina são do servidor. */
@Injectable({ providedIn: 'root' })
export class ListaEsperaServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/lista-espera`;

  listar(): Observable<ListaEspera> { return this.http.get<ListaEspera>(this.base); }
  incluir(n: NovaEntradaLista): Observable<EntradaLista> { return this.http.post<EntradaLista>(this.base, n); }
  retirar(id: number): Observable<void> { return this.http.delete<void>(`${this.base}/${id}`); }
  ofertar(vagaId: number, entradaId: number): Observable<VagaLista> {
    return this.http.post<VagaLista>(`${this.base}/vagas/${vagaId}/ofertar`, { entradaId });
  }
  /** A vaga que o cancelamento abriu, com quem combina (painel da consulta na agenda). */
  vagaDaConsulta(consultaId: number): Observable<VagaDaConsulta> {
    return this.http.get<VagaDaConsulta>(`${this.base}/vagas/da-consulta/${consultaId}`);
  }
  configuracao(): Observable<ConfiguracaoListaEspera> { return this.http.get<ConfiguracaoListaEspera>(`${this.base}/configuracao`); }
  configurar(a: AlteracaoListaEspera): Observable<ConfiguracaoListaEspera> {
    return this.http.put<ConfiguracaoListaEspera>(`${this.base}/configuracao`, a);
  }
}
