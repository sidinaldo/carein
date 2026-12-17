import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { CampoAnamnese, DocumentoClinico, ModeloAnamnese, Prontuario, RegistroClinico } from '../modelos';

/** O prontuário. Cifra, assinatura, quem pode e a trilha são do servidor: aqui só se pede e mostra. */
@Injectable({ providedIn: 'root' })
export class ProntuarioServico {
  private http = inject(HttpClient);
  private base(pacienteId: number) { return `${API}/pacientes/${pacienteId}/prontuario`; }

  abrir(pacienteId: number): Observable<Prontuario> { return this.http.get<Prontuario>(this.base(pacienteId)); }
  criar(pacienteId: number, r: { tipo: string; consultaId: number | null; texto?: string; modeloId?: number; respostas?: Record<string, string | null> }): Observable<RegistroClinico> {
    return this.http.post<RegistroClinico>(`${this.base(pacienteId)}/registros`, r);
  }
  editar(pacienteId: number, id: number, e: { texto?: string; respostas?: Record<string, string | null> }): Observable<RegistroClinico> {
    return this.http.put<RegistroClinico>(`${this.base(pacienteId)}/registros/${id}`, e);
  }
  descartar(pacienteId: number, id: number): Observable<void> { return this.http.delete<void>(`${this.base(pacienteId)}/registros/${id}`); }
  assinar(pacienteId: number, id: number): Observable<RegistroClinico> {
    return this.http.post<RegistroClinico>(`${this.base(pacienteId)}/registros/${id}/assinar`, null);
  }
  adendar(pacienteId: number, id: number, texto: string): Observable<RegistroClinico> {
    return this.http.post<RegistroClinico>(`${this.base(pacienteId)}/registros/${id}/adendos`, { texto });
  }
  anexar(pacienteId: number, arquivo: File, tipo: string, descricao: string): Observable<DocumentoClinico> {
    const f = new FormData();
    f.append('arquivo', arquivo); f.append('tipo', tipo); f.append('descricao', descricao);
    return this.http.post<DocumentoClinico>(`${this.base(pacienteId)}/documentos`, f);
  }
  baixar(pacienteId: number, documentoId: number): Observable<Blob> {
    return this.http.get(`${this.base(pacienteId)}/documentos/${documentoId}/arquivo`, { responseType: 'blob' });
  }
  exportar(pacienteId: number): Observable<Blob> { return this.http.get(`${this.base(pacienteId)}/exportacao`, { responseType: 'blob' }); }

  criarModelo(m: { nome: string; especialidadeId: number | null; campos: CampoAnamnese[]; ativo: boolean }): Observable<ModeloAnamnese> {
    return this.http.post<ModeloAnamnese>(`${API}/modelos-anamnese`, m);
  }
}
