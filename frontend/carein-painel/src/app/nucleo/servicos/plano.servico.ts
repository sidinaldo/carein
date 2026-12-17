import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { CobrancaPlano, PlanoDaClinica } from '../modelos';

/** O plano da clínica (só o dono). O valor de qualquer cobrança vem do servidor: daqui nunca sai preço. */
@Injectable({ providedIn: 'root' })
export class PlanoServico {
  private http = inject(HttpClient);
  obter(): Observable<PlanoDaClinica> { return this.http.get<PlanoDaClinica>(`${API}/plano`); }
  /** CPF ou CNPJ de quem paga (validado no servidor). */
  documento(documento: string): Observable<void> { return this.http.put<void>(`${API}/plano/documento-cobranca`, { documento }); }
  /** Assina o plano pago no gateway (mensal; Pix, boleto ou cartão). Devolve a mensalidade em aberto. */
  assinar(): Observable<CobrancaPlano | null> { return this.http.post<CobrancaPlano | null>(`${API}/plano/assinatura`, null); }
}

export const ESTADOS_PLANO: Record<string, string> = {
  piloto: 'Piloto', piloto_vencido: 'Piloto encerrado', em_dia: 'Em dia', em_atraso: 'Pagamento atrasado',
  vencido: 'Vencido', cancelado: 'Cancelado'
};

export function reais(centavos: number | null): string {
  return centavos === null ? 'sem preço definido'
    : (centavos / 100).toLocaleString('pt-BR', { style: 'currency', currency: 'BRL' });
}

export function diaBr(iso: string | null): string {
  return iso && iso.length >= 10 ? `${iso.slice(8, 10)}/${iso.slice(5, 7)}/${iso.slice(0, 4)}` : '';
}
