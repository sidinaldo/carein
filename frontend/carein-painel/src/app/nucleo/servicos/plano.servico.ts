import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { CobrancaPlano, PlanoDaClinica, CancelamentoPlano, Periodicidade, OpcaoUpgrade, OpcaoDowngrade, VendaDePlanos } from '../modelos';

/** O plano da clínica (só o dono). O valor de qualquer cobrança vem do servidor: daqui nunca sai preço. */
@Injectable({ providedIn: 'root' })
export class PlanoServico {
  private http = inject(HttpClient);
  obter(): Observable<PlanoDaClinica> { return this.http.get<PlanoDaClinica>(`${API}/plano`); }
  /** CPF ou CNPJ de quem paga (validado no servidor). */
  documento(documento: string): Observable<void> { return this.http.put<void>(`${API}/plano/documento-cobranca`, { documento }); }
  /** Assina o plano pago no gateway (mensal; Pix, boleto ou cartão). Devolve a mensalidade em aberto. */
  assinar(periodicidade: Periodicidade = 'mensal'): Observable<CobrancaPlano | null> {
    return this.http.post<CobrancaPlano | null>(`${API}/plano/assinatura`, { periodicidade });
  }
  /** O que acontece se cancelar agora (acerto do anual, até quando usa). Não muda nada. */
  simularCancelamento(): Observable<CancelamentoPlano> { return this.http.get<CancelamentoPlano>(`${API}/plano/cancelamento`); }
  cancelar(): Observable<CancelamentoPlano> { return this.http.post<CancelamentoPlano>(`${API}/plano/cancelamento`, null); }
  /** Anual: não renovar ao fim do ano em curso (o ano pago continua valendo). */
  cancelarRenovacao(): Observable<PlanoDaClinica> { return this.http.delete<PlanoDaClinica>(`${API}/plano/renovacao`); }
  /** Troca a forma de pagamento: anual → mensal no fim do ano; mensal → anual no próximo vencimento. */
  trocarPeriodicidade(periodicidade: Periodicidade): Observable<PlanoDaClinica> {
    return this.http.put<PlanoDaClinica>(`${API}/plano/periodicidade`, { periodicidade });
  }
  passarParaMensal(): Observable<PlanoDaClinica> { return this.trocarPeriodicidade('mensal'); }
  downgrades(): Observable<OpcaoDowngrade[]> { return this.http.get<OpcaoDowngrade[]>(`${API}/plano/downgrades`); }
  /** Desfaz o plano menor agendado. */
  desfazerTroca(): Observable<PlanoDaClinica> { return this.http.delete<PlanoDaClinica>(`${API}/plano/troca`); }
  /** Os planos à venda e o pedido em análise, para a clínica que ainda não assina. */
  venda(): Observable<VendaDePlanos> { return this.http.get<VendaDePlanos>(`${API}/plano/venda`); }
  /** "Quero contratar": só pede. Quem troca o plano é o operador. */
  pedir(planoId: number, observacao: string | null): Observable<VendaDePlanos> {
    return this.http.post<VendaDePlanos>(`${API}/plano/pedido`, { planoId, observacao });
  }
  cancelarPedido(): Observable<VendaDePlanos> { return this.http.delete<VendaDePlanos>(`${API}/plano/pedido`); }
  upgrades(): Observable<OpcaoUpgrade[]> { return this.http.get<OpcaoUpgrade[]>(`${API}/plano/upgrades`); }
  /** Plano maior: vale na hora, com a diferença dos meses que faltam numa cobrança à parte. Plano menor: fica agendado para o fim do período pago. */
  trocarPlano(planoId: number): Observable<PlanoDaClinica> { return this.http.put<PlanoDaClinica>(`${API}/plano/troca`, { planoId }); }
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
