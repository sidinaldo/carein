import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { Consulta, ConsultaDetalhe, NovaConsulta, Remarcacao } from '../modelos';

/** Consultas. A reserva, o conflito, o encaixe e a máquina de estados são do servidor; aqui só se pede. */
@Injectable({ providedIn: 'root' })
export class ConsultasServico {
  private http = inject(HttpClient);

  listar(de: string, ate: string, profissionalId?: number | null): Observable<Consulta[]> {
    const params: Record<string, string | number> = { de, ate };
    if (profissionalId) params['profissionalId'] = profissionalId;
    return this.http.get<Consulta[]>(`${API}/consultas`, { params });
  }
  obter(id: number): Observable<ConsultaDetalhe> { return this.http.get<ConsultaDetalhe>(`${API}/consultas/${id}`); }
  marcar(n: NovaConsulta): Observable<Consulta> { return this.http.post<Consulta>(`${API}/consultas`, n); }
  remarcar(id: number, r: Remarcacao): Observable<Consulta> { return this.http.post<Consulta>(`${API}/consultas/${id}/remarcar`, r); }
  mudarEstado(id: number, estado: string, motivo: string | null): Observable<Consulta> {
    return this.http.post<Consulta>(`${API}/consultas/${id}/estado`, { estado, motivo });
  }
  indicarRetorno(id: number, prazoDias: number): Observable<Consulta> {
    return this.http.put<Consulta>(`${API}/consultas/${id}/retorno`, { prazoDias });
  }
  // Sala de espera (Fase 4): só no dia, conferido no servidor.
  checkIn(id: number): Observable<Consulta> { return this.http.post<Consulta>(`${API}/consultas/${id}/check-in`, null); }
  desfazerCheckIn(id: number): Observable<Consulta> { return this.http.delete<Consulta>(`${API}/consultas/${id}/check-in`); }
  chamar(id: number): Observable<Consulta> { return this.http.post<Consulta>(`${API}/consultas/${id}/chamar`, null); }
  /** Encerra quem está em atendimento com o mesmo profissional e chama este, de uma vez. */
  encerrarEChamar(id: number): Observable<Consulta> { return this.http.post<Consulta>(`${API}/consultas/${id}/encerrar-e-chamar`, null); }
  finalizar(id: number): Observable<Consulta> { return this.http.post<Consulta>(`${API}/consultas/${id}/finalizar`, null); }
}
