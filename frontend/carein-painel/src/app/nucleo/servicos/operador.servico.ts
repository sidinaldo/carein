import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { erroAo } from '../erros';
import { DescontoDoOperador, NovoDesconto, PreviaDeDesconto,
  AlertasWhatsapp, AlteracaoLimite, ClinicaCriada, ClinicaDoOperador, ConviteDoOperador, DadosPlano, DetalheClinicaOperador, DocumentoLegal,
  DocumentoPublicado, NovaClinica, OpcaoDeTipoDeClinica, PedidoDePlano, PreviaDoModelo, PlanoCatalogo, PlanoDaClinicaResumo, PreviaDePlano
} from '../modelos';

/** A área do operador SoftIO. A chave (X-Chave-Admin) é digitada ao abrir a tela e fica SÓ nesta
 *  instância, na memória da aba: nada de localStorage, sessionStorage, cookie ou URL. Ela abre TODAS as
 *  clínicas, e o sessionStorage fica ao alcance de qualquer script da página (uma falha de XSS a levaria).
 *  Recarregou, digita de novo; a tela guarda só a aba e a clínica aberta, para voltar ao mesmo lugar. */
@Injectable({ providedIn: 'root' })
export class OperadorServico {
  private http = inject(HttpClient);
  private chave = signal<string | null>(null);
  readonly temChave = () => this.chave() !== null;

  /** O servidor não aceitou a chave: a tela volta ao pedido e diz isso, venha a recusa de onde vier. */
  readonly recusada = signal(false);

  usar(chave: string) { this.recusada.set(false); this.chave.set(chave.trim() || null); }
  esquecer() { this.chave.set(null); }

  /** A frase da falha. 401 = chave errada: esquece a chave, e a tela volta ao pedido. */
  falha(e: unknown, acao: string): string {
    if ((e as { status?: number })?.status === 401) { this.esquecer(); this.recusada.set(true); }
    return erroAo(e, acao);
  }

  private get opcoes() { return { headers: new HttpHeaders({ 'X-Chave-Admin': this.chave() ?? '' }) }; }
  private base = `${API}/admin/operador/clinicas`;

  clinicas(): Observable<ClinicaDoOperador[]> { return this.http.get<ClinicaDoOperador[]>(this.base, this.opcoes); }
  detalhe(id: number): Observable<DetalheClinicaOperador> { return this.http.get<DetalheClinicaOperador>(`${this.base}/${id}`, this.opcoes); }
  bloquear(id: number, motivo: string): Observable<ClinicaDoOperador> {
    return this.http.post<ClinicaDoOperador>(`${this.base}/${id}/bloqueio`, { motivo }, this.opcoes);
  }
  desbloquear(id: number): Observable<ClinicaDoOperador> { return this.http.delete<ClinicaDoOperador>(`${this.base}/${id}/bloqueio`, this.opcoes); }
  marcarDemonstracao(id: number, demonstracao: boolean): Observable<ClinicaDoOperador> {
    return this.http.put<ClinicaDoOperador>(`${this.base}/${id}/demonstracao`, { demonstracao }, this.opcoes);
  }
  convite(id: number, usuarioId: number): Observable<ConviteDoOperador> {
    return this.http.post<ConviteDoOperador>(`${this.base}/${id}/usuarios/${usuarioId}/convite`, null, this.opcoes);
  }

  novaSenha(id: number, usuarioId: number): Observable<ConviteDoOperador> {
    return this.http.post<ConviteDoOperador>(`${this.base}/${id}/usuarios/${usuarioId}/nova-senha`, null, this.opcoes);
  }
  planos(): Observable<PlanoCatalogo[]> { return this.http.get<PlanoCatalogo[]>(`${API}/admin/operador/planos`, this.opcoes); }
  criarPlano(d: DadosPlano): Observable<PlanoCatalogo> { return this.http.post<PlanoCatalogo>(`${API}/admin/operador/planos`, d, this.opcoes); }
  alterarPlano(id: number, d: DadosPlano): Observable<PlanoCatalogo> { return this.http.put<PlanoCatalogo>(`${API}/admin/operador/planos/${id}`, d, this.opcoes); }
  previaDoPlano(id: number, d: DadosPlano): Observable<PreviaDePlano> {
    return this.http.post<PreviaDePlano>(`${API}/admin/operador/planos/${id}/previa`, d, this.opcoes);
  }
  definirPlano(clinicaId: number, planoId: number, pilotoAte: string | null, confirmarExcedente = false): Observable<PlanoDaClinicaResumo> {
    return this.http.put<PlanoDaClinicaResumo>(`${this.base}/${clinicaId}/plano`, { planoId, pilotoAte, confirmarExcedente }, this.opcoes);
  }
  previaDaClinica(clinicaId: number, planoId: number, pilotoAte: string | null): Observable<PreviaDePlano> {
    return this.http.post<PreviaDePlano>(`${this.base}/${clinicaId}/plano/previa`, { planoId, pilotoAte }, this.opcoes);
  }

  previaDoDesconto(clinicaId: number, d: NovoDesconto, planoParaSimular: number | null = null): Observable<PreviaDeDesconto> {
    return this.http.post<PreviaDeDesconto>(`${this.base}/${clinicaId}/desconto/previa`, { ...d, planoParaSimular }, this.opcoes);
  }
  darDesconto(clinicaId: number, d: NovoDesconto): Observable<DescontoDoOperador> {
    return this.http.post<DescontoDoOperador>(`${this.base}/${clinicaId}/desconto`, d, this.opcoes);
  }
  encerrarDesconto(clinicaId: number): Observable<void> { return this.http.delete<void>(`${this.base}/${clinicaId}/desconto`, this.opcoes); }

  pedidos(): Observable<PedidoDePlano[]> { return this.http.get<PedidoDePlano[]>(`${API}/admin/operador/pedidos`, this.opcoes); }
  recusarPedido(id: number, motivo: string): Observable<void> {
    return this.http.post<void>(`${API}/admin/operador/pedidos/${id}/recusa`, { motivo }, this.opcoes);
  }

  // As rotas da área admin que ficam fora de /operador.
  criarClinica(c: NovaClinica): Observable<ClinicaCriada> { return this.http.post<ClinicaCriada>(`${API}/admin/clinicas`, c, this.opcoes); }
  tiposDeClinica(): Observable<OpcaoDeTipoDeClinica[]> { return this.http.get<OpcaoDeTipoDeClinica[]>(`${API}/admin/operador/modelos`, this.opcoes); }
  previaDoModelo(tipo: string, areas: string[]): Observable<PreviaDoModelo> {
    return this.http.get<PreviaDoModelo>(`${API}/admin/operador/modelos/previa`, { ...this.opcoes, params: { tipo, areas } });
  }
  mudarLimite(clinicaId: number, a: AlteracaoLimite): Observable<{ limite: number; emUso: number; doPlano: boolean }> {
    return this.http.put<{ limite: number; emUso: number; doPlano: boolean }>(`${API}/admin/clinicas/${clinicaId}/limite-conexoes`, a, this.opcoes);
  }
  mudarOficial(clinicaId: number, liberado: boolean): Observable<unknown> {
    return this.http.put(`${API}/admin/clinicas/${clinicaId}/whatsapp-oficial`, { liberado }, this.opcoes);
  }
  alertas(): Observable<AlertasWhatsapp> { return this.http.get<AlertasWhatsapp>(`${API}/admin/whatsapp/alertas`, this.opcoes); }
  documentos(): Observable<DocumentoPublicado[]> { return this.http.get<DocumentoPublicado[]>(`${API}/admin/documentos-legais`, this.opcoes); }
  documento(id: number): Observable<DocumentoLegal> { return this.http.get<DocumentoLegal>(`${API}/admin/documentos-legais/${id}`, this.opcoes); }
  publicarDocumento(d: { tipo: string; versao: string; titulo: string; conteudo: string }): Observable<DocumentoLegal> {
    return this.http.post<DocumentoLegal>(`${API}/admin/documentos-legais`, d, this.opcoes);
  }
}
