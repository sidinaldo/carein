import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { ClinicaDoOperador, ConviteDoOperador, DetalheClinicaOperador } from '../modelos';

/** A área do operador SoftIO. A chave (X-Chave-Admin) é digitada ao abrir a tela e fica SÓ nesta
 *  instância, na memória da aba (decisão do Muse): nada de localStorage, sessionStorage, cookie ou URL.
 *  Recarregou ou fechou a aba, digita de novo. */
@Injectable({ providedIn: 'root' })
export class OperadorServico {
  private http = inject(HttpClient);
  private chave = signal<string | null>(null);
  readonly temChave = () => this.chave() !== null;

  usar(chave: string) { this.chave.set(chave.trim() || null); }
  esquecer() { this.chave.set(null); }

  private get opcoes() { return { headers: new HttpHeaders({ 'X-Chave-Admin': this.chave() ?? '' }) }; }
  private base = `${API}/admin/operador/clinicas`;

  clinicas(): Observable<ClinicaDoOperador[]> { return this.http.get<ClinicaDoOperador[]>(this.base, this.opcoes); }
  detalhe(id: number): Observable<DetalheClinicaOperador> { return this.http.get<DetalheClinicaOperador>(`${this.base}/${id}`, this.opcoes); }
  bloquear(id: number, motivo: string): Observable<ClinicaDoOperador> {
    return this.http.post<ClinicaDoOperador>(`${this.base}/${id}/bloqueio`, { motivo }, this.opcoes);
  }
  desbloquear(id: number): Observable<ClinicaDoOperador> { return this.http.delete<ClinicaDoOperador>(`${this.base}/${id}/bloqueio`, this.opcoes); }
  convite(id: number, usuarioId: number): Observable<ConviteDoOperador> {
    return this.http.post<ConviteDoOperador>(`${this.base}/${id}/usuarios/${usuarioId}/convite`, null, this.opcoes);
  }
}
