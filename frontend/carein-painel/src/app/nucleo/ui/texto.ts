/** Plural normal em português: "1 falta", "3 faltas" — nunca "falta(s)". */
export function plural(n: number, um: string, varios: string): string { return `${n} ${n === 1 ? um : varios}`; }

/** Telefone como se lê no Brasil: "+55 (84) 98888-7777" ou "(84) 3222-1111". Fora do padrão, volta como veio. */
export function telefoneBr(numero: string | null | undefined): string {
  if (!numero) return '';
  let d = numero.replace(/\D/g, '');
  let ddi = '';
  if ((d.length === 12 || d.length === 13) && d.startsWith('55')) { ddi = '+55 '; d = d.slice(2); }
  if (d.length !== 10 && d.length !== 11) return numero;
  const meio = d.length === 11 ? 7 : 6;
  return `${ddi}(${d.slice(0, 2)}) ${d.slice(2, meio)}-${d.slice(meio)}`;
}

/** Data da API ("aaaa-mm-dd" ou "aaaa-mm-dd hh:mm") em pt-BR ("dd/mm/aaaa", com a hora quando vier). */
export function dataBr(s: string): string { const [d, h] = s.split(' '); const [a, m, dd] = d.split('-'); return `${dd}/${m}/${a}${h ? ' ' + h : ''}`; }

/** Link tel: com DDI (ligar pelo celular ou pelo softphone); sem número, null. */
export function linkTel(fone: string | null | undefined): string | null {
  const d = (fone ?? '').replace(/\D/g, '');
  if (!d) return null;
  return 'tel:+' + (d.startsWith('55') && d.length >= 12 ? '' : '55') + d;
}

// ---------------------------------------------------------------- lista de espera
export const DIAS = ['dom', 'seg', 'ter', 'qua', 'qui', 'sex', 'sáb'];

/** "Dias úteis, de manhã" / "Seg, qua e sex, à tarde" / "Qualquer dia e horário". */
export function preferenciaLegivel(dias: number[], turno: string): string {
  const d = [...new Set(dias)].sort((a, b) => a - b);
  const qualquerDia = d.length === 0 || d.length === 7;
  const juntar = (xs: string[]) => xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} e ${xs[xs.length - 1]}`;
  let textoDias: string;
  if (qualquerDia) textoDias = 'qualquer dia';
  else if (d.join() === '1,2,3,4,5') textoDias = 'dias úteis';
  else if (d.join() === '0,6') textoDias = 'fim de semana';
  else if (d.length >= 3 && d[d.length - 1] - d[0] === d.length - 1) textoDias = `${DIAS[d[0]]} a ${DIAS[d[d.length - 1]]}`;
  else textoDias = juntar(d.map(x => DIAS[x]));
  const textoTurno = turno === 'manha' ? 'de manhã' : turno === 'tarde' ? 'à tarde' : '';
  const frase = qualquerDia && !textoTurno ? 'qualquer dia e horário' : textoTurno ? `${textoDias}, ${textoTurno}` : `${textoDias}, qualquer horário`;
  return frase.charAt(0).toUpperCase() + frase.slice(1);
}
