import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { AceiteLegal, DocumentoLegal, Encarregado, PendenciasLegais, PrazoSolicitacao, PrivacidadePaciente, SolicitacaoTitular } from '../modelos';

/** LGPD: documentos e aceite, consentimento, pedidos do titular. As regras são do servidor. */
@Injectable({ providedIn: 'root' })
export class LgpdServico {
  private http = inject(HttpClient);

  documento(tipo: string): Observable<DocumentoLegal> { return this.http.get<DocumentoLegal>(`${API}/legal/${tipo}`); }
  pendencias(): Observable<PendenciasLegais> { return this.http.get<PendenciasLegais>(`${API}/legal/pendencias`); }
  aceitar(documentoIds: number[]): Observable<void> { return this.http.post<void>(`${API}/legal/aceites`, { documentoIds }); }
  aceites(): Observable<AceiteLegal[]> { return this.http.get<AceiteLegal[]>(`${API}/legal/aceites`); }

  privacidade(pacienteId: number): Observable<PrivacidadePaciente> {
    return this.http.get<PrivacidadePaciente>(`${API}/pacientes/${pacienteId}/privacidade`);
  }
  /** `como`: no balcão, por telefone. Fica no histórico do paciente. */
  autorizarLembretes(pacienteId: number, como: string): Observable<void> {
    return this.http.post<void>(`${API}/pacientes/${pacienteId}/autorizacao-lembrete`, { como });
  }
  exportar(pacienteId: number): Observable<Blob> { return this.http.get(`${API}/pacientes/${pacienteId}/exportacao`, { responseType: 'blob' }); }
  anonimizar(pacienteId: number): Observable<void> { return this.http.post<void>(`${API}/pacientes/${pacienteId}/anonimizar`, null); }

  solicitacoes(estado?: string): Observable<SolicitacaoTitular[]> {
    return this.http.get<SolicitacaoTitular[]>(`${API}/lgpd/solicitacoes`, { params: estado ? { estado } : {} });
  }
  /** Prazo de um pedido registrado agora: o servidor calcula (15 dias, no fuso da clínica). */
  prazo(): Observable<PrazoSolicitacao> { return this.http.get<PrazoSolicitacao>(`${API}/lgpd/solicitacoes/prazo`); }
  /** `canal` guia o contato: 'whatsapp' (telefone com DDD) ou 'email'; nulo = sem contato. */
  registrar(s: { pacienteId: number | null; nome: string | null; contato: string | null; canal: 'whatsapp' | 'email' | null; tipo: string; detalhe: string | null }): Observable<SolicitacaoTitular> {
    return this.http.post<SolicitacaoTitular>(`${API}/lgpd/solicitacoes`, s);
  }
  concluir(id: number, atendida: boolean, resposta: string | null): Observable<SolicitacaoTitular> {
    return this.http.post<SolicitacaoTitular>(`${API}/lgpd/solicitacoes/${id}/concluir`, { atendida, resposta });
  }
  encarregado(): Observable<Encarregado> { return this.http.get<Encarregado>(`${API}/lgpd/encarregado`); }
  alterarEncarregado(e: Encarregado): Observable<Encarregado> { return this.http.put<Encarregado>(`${API}/lgpd/encarregado`, e); }
}
