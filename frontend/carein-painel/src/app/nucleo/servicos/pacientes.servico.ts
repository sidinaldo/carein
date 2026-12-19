import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { DadosPaciente, Paciente, PacienteDetalhe, PacienteResumo } from '../modelos';

/** Pacientes. Buscar e ver é `ver_pacientes`; cadastrar e editar, `gerenciar_pacientes`. Toda regra
 *  (telefone, CPF, repetição) é do servidor; a tela mostra a frase dele. */
@Injectable({ providedIn: 'root' })
export class PacientesServico {
  private http = inject(HttpClient);

  /** `filtro`: 'hoje' (quem ainda vem hoje) ou 'faltosos' (quem já faltou, quem mais faltou primeiro). */
  buscar(busca: string, inativos = false, filtro: 'hoje' | 'faltosos' | null = null): Observable<PacienteResumo[]> {
    return this.http.get<PacienteResumo[]>(`${API}/pacientes`, { params: filtro ? { busca, inativos, filtro } : { busca, inativos } });
  }
  obter(id: number): Observable<PacienteDetalhe> { return this.http.get<PacienteDetalhe>(`${API}/pacientes/${id}`); }
  criar(d: DadosPaciente): Observable<Paciente> { return this.http.post<Paciente>(`${API}/pacientes`, d); }
  alterar(id: number, d: DadosPaciente): Observable<Paciente> { return this.http.put<Paciente>(`${API}/pacientes/${id}`, d); }
}
