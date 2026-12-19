import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { Bloqueio, DisponibilidadeDoDia, ExcecaoGrade, Feriado, Grade, Horario, NovoBloqueio, OfertaDeHorarios, QuemAtendeHoje, TurnoSemanal } from '../modelos';

/** Grade, exceções, bloqueios e feriados. Toda hora é local da clínica, em texto; o servidor converte. */
@Injectable({ providedIn: 'root' })
export class GradeServico {
  private http = inject(HttpClient);

  grade(prof: number): Observable<Grade> { return this.http.get<Grade>(`${API}/profissionais/${prof}/grade`); }
  salvarGrade(prof: number, turnos: TurnoSemanal[]): Observable<Grade> {
    return this.http.put<Grade>(`${API}/profissionais/${prof}/grade`, { turnos });
  }

  /** Valida e conta as consultas que ficariam fora, sem gravar. */
  simularGrade(prof: number, turnos: TurnoSemanal[]): Observable<Grade> {
    return this.http.post<Grade>(`${API}/profissionais/${prof}/grade/simular`, { turnos });
  }
  hoje(): Observable<QuemAtendeHoje> { return this.http.get<QuemAtendeHoje>(`${API}/grade/hoje`); }

  excecoes(prof: number): Observable<ExcecaoGrade[]> { return this.http.get<ExcecaoGrade[]>(`${API}/profissionais/${prof}/excecoes`); }
  definirExcecao(prof: number, data: string, motivo: string | null, turnos: Horario[]): Observable<ExcecaoGrade> {
    return this.http.put<ExcecaoGrade>(`${API}/profissionais/${prof}/excecoes/${data}`, { motivo, turnos });
  }
  removerExcecao(prof: number, data: string): Observable<void> {
    return this.http.delete<void>(`${API}/profissionais/${prof}/excecoes/${data}`);
  }
  disponibilidade(prof: number, data: string): Observable<DisponibilidadeDoDia> {
    return this.http.get<DisponibilidadeDoDia>(`${API}/profissionais/${prof}/disponibilidade`, { params: { data } });
  }

  /** O motor de slots: horários livres na duração do tipo (ou a padrão do profissional). */
  horarios(prof: number, de: string, tipoConsultaId?: number | null, ate?: string, especialidadeId?: number | null): Observable<OfertaDeHorarios> {
    const params: Record<string, string | number> = { de };
    if (especialidadeId) params['especialidadeId'] = especialidadeId;
    if (ate) params['ate'] = ate;
    if (tipoConsultaId) params['tipoConsultaId'] = tipoConsultaId;
    return this.http.get<OfertaDeHorarios>(`${API}/profissionais/${prof}/horarios`, { params });
  }

  bloqueios(): Observable<Bloqueio[]> { return this.http.get<Bloqueio[]>(`${API}/bloqueios`); }
  criarBloqueio(b: NovoBloqueio): Observable<Bloqueio> { return this.http.post<Bloqueio>(`${API}/bloqueios`, b); }
  removerBloqueio(id: number): Observable<void> { return this.http.delete<void>(`${API}/bloqueios/${id}`); }

  feriados(ano: number): Observable<Feriado[]> { return this.http.get<Feriado[]>(`${API}/feriados`, { params: { ano } }); }
  criarFeriado(data: string, nome: string): Observable<Feriado> { return this.http.post<Feriado>(`${API}/feriados`, { data, nome }); }
  importarFeriados(ano: number): Observable<Feriado[]> { return this.http.post<Feriado[]>(`${API}/feriados/importar`, { ano }); }
  removerFeriado(id: number): Observable<void> { return this.http.delete<void>(`${API}/feriados/${id}`); }
}

export const DIAS_SEMANA = ['Domingo', 'Segunda', 'Terça', 'Quarta', 'Quinta', 'Sexta', 'Sábado'];
export const TIPOS_BLOQUEIO: Record<string, string> = { ferias: 'Férias', congresso: 'Congresso', sala: 'Sala indisponível', outro: 'Outro' };
export const RECORRENCIAS: Record<string, string> = { nenhuma: 'Não repete', semanal: 'Toda semana', anual: 'Todo ano' };
