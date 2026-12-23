import { SituacaoEnvio } from '../../nucleo/modelos';

/** O estado de uma seção no menu da Clínica. `falta`: pede atenção (número desconectado, modelo em análise). */
export interface ResumoSecao { texto: string; falta?: boolean; }

/** O estado EFETIVO que o servidor manda; ligado na configuração não basta para dizer "Ligados". */
export function resumoDoEnvio(c: { ativo: boolean; situacao?: SituacaoEnvio | null }, ligado: string, desligado: string): ResumoSecao {
  if (!c.situacao) return { texto: c.ativo ? ligado : desligado };
  return { texto: c.situacao.curto, falta: c.situacao.codigo === 'nao_envia' || c.situacao.codigo === 'limitado' };
}
