import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { ModeloMensagem, ModelosDaClinica, NovoModelo } from '../modelos';

/** Os templates da API oficial (`api/modelos`, só o dono, só com o oficial liberado). */
@Injectable({ providedIn: 'root' })
export class ModelosServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/modelos`;

  listar(): Observable<ModelosDaClinica> { return this.http.get<ModelosDaClinica>(this.base); }
  criar(novo: NovoModelo): Observable<{ id: number }> { return this.http.post<{ id: number }>(this.base, novo); }
  editar(id: number, novo: NovoModelo): Observable<void> { return this.http.put<void>(`${this.base}/${id}`, novo); }
  submeter(id: number): Observable<ModeloMensagem> { return this.http.post<ModeloMensagem>(`${this.base}/${id}/submeter`, {}); }
  atualizar(id: number): Observable<ModeloMensagem> { return this.http.post<ModeloMensagem>(`${this.base}/${id}/atualizar`, {}); }
  /** Manda o template aprovado, com dados de exemplo, a um número da clínica (não vira conversa). */
  testar(id: number, telefone: string): Observable<{ para: string; texto: string }> {
    return this.http.post<{ para: string; texto: string }>(`${this.base}/${id}/testar`, { telefone });
  }
  excluir(id: number): Observable<void> { return this.http.delete<void>(`${this.base}/${id}`); }
}
