import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { Especialidade, OpcoesProfissional, Profissional, ProfissionalDesativado, ProfissionalEdicao, TipoConsulta } from '../modelos';

/** Profissionais, especialidades e tipos de consulta. Ler é de toda a equipe; alterar pede
 *  `gerenciar_cadastros` — quem decide é o servidor. */
@Injectable({ providedIn: 'root' })
export class CadastrosServico {
  private http = inject(HttpClient);

  especialidades(todas = true): Observable<Especialidade[]> {
    return this.http.get<Especialidade[]>(`${API}/especialidades`, { params: { incluirInativas: todas } });
  }
  criarEspecialidade(nome: string): Observable<Especialidade> {
    return this.http.post<Especialidade>(`${API}/especialidades`, { nome });
  }
  alterarEspecialidade(id: number, nome: string, ativa: boolean): Observable<Especialidade> {
    return this.http.put<Especialidade>(`${API}/especialidades/${id}`, { nome, ativa });
  }

  profissionais(todos = true): Observable<Profissional[]> {
    return this.http.get<Profissional[]>(`${API}/profissionais`, { params: { incluirInativos: todos } });
  }
  opcoesProfissional(): Observable<OpcoesProfissional> {
    return this.http.get<OpcoesProfissional>(`${API}/profissionais/opcoes`);
  }
  desativarProfissional(id: number, motivo: string): Observable<ProfissionalDesativado> {
    return this.http.post<ProfissionalDesativado>(`${API}/profissionais/${id}/desativar`, { motivo });
  }
  criarProfissional(p: Omit<ProfissionalEdicao, 'ativo'>): Observable<Profissional> {
    return this.http.post<Profissional>(`${API}/profissionais`, p);
  }
  alterarProfissional(id: number, p: ProfissionalEdicao): Observable<Profissional> {
    return this.http.put<Profissional>(`${API}/profissionais/${id}`, p);
  }

  tipos(todos = true): Observable<TipoConsulta[]> {
    return this.http.get<TipoConsulta[]>(`${API}/tipos-consulta`, { params: { incluirInativos: todos } });
  }
  criarTipo(t: Omit<TipoConsulta, 'id' | 'ativo'>): Observable<TipoConsulta> {
    return this.http.post<TipoConsulta>(`${API}/tipos-consulta`, t);
  }
  alterarTipo(id: number, t: Omit<TipoConsulta, 'id'>): Observable<TipoConsulta> {
    return this.http.put<TipoConsulta>(`${API}/tipos-consulta/${id}`, t);
  }
}
