import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { ClinicaDoOperador, ConviteDoOperador, DadosPlano, DetalheClinicaOperador, PlanoCatalogo, PlanoDaClinicaResumo } from '../modelos';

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

  planos(): Observable<PlanoCatalogo[]> { return this.http.get<PlanoCatalogo[]>(`${API}/admin/operador/planos`, this.opcoes); }
  criarPlano(d: DadosPlano): Observable<PlanoCatalogo> { return this.http.post<PlanoCatalogo>(`${API}/admin/operador/planos`, d, this.opcoes); }
  alterarPlano(id: number, d: DadosPlano): Observable<PlanoCatalogo> { return this.http.put<PlanoCatalogo>(`${API}/admin/operador/planos/${id}`, d, this.opcoes); }
  definirPlano(clinicaId: number, planoId: number, pilotoAte: string | null): Observable<PlanoDaClinicaResumo> {
    return this.http.put<PlanoDaClinicaResumo>(`${this.base}/${clinicaId}/plano`, { planoId, pilotoAte }, this.opcoes);
  }
}
