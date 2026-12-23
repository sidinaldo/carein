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

const DIAS_CURTOS = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];
/** O dia e a hora de uma consulta, vaga ou aviso: "Qui, 24/12 às 10:30". O ano só aparece quando não é o atual;
 *  sem hora, só o dia. Aceita "aaaa-mm-ddThh:mm" e "aaaa-mm-dd hh:mm". */
export function quandoBr(iso: string, anoAtual = new Date().getFullYear()): string {
  const [d, h] = iso.split(/[T ]/);
  const [a, m, dia] = d.split('-').map(Number);
  const dois = (n: number) => String(n).padStart(2, '0');
  return `${DIAS_CURTOS[new Date(a, m - 1, dia).getDay()]}, ${dois(dia)}/${dois(m)}${a === anoAtual ? '' : '/' + a}${h ? ' às ' + h.slice(0, 5) : ''}`;
}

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

// ---------------------------------------------------------------- telefone digitado
/** Máscara enquanto digita: "(84) 3222-4455" / "(84) 98888-7777"; 0800 fica "0800 123 4567".
 *  Só formata: quem diz se vale é o servidor. */
export function mascaraTelefone(v: string | null | undefined): string {
  let d = (v ?? '').replace(/\D/g, '');
  if (/^0[358]00/.test(d)) { d = d.slice(0, 11); return [d.slice(0, 4), d.slice(4, 7), d.slice(7)].filter(Boolean).join(' '); }
  if (d.length > 11 && d.startsWith('55')) d = d.slice(2);
  d = d.slice(0, 11);
  if (d.length === 0) return '';
  if (d.length <= 2) return `(${d}`;
  const ddd = d.slice(0, 2), n = d.slice(2);
  if (n.length <= 4) return `(${ddd}) ${n}`;
  const corte = n.length === 9 ? 5 : 4;
  return `(${ddd}) ${n.slice(0, corte)}-${n.slice(corte)}`;
}
/** Aviso no campo antes de salvar: número incompleto (o servidor confere de novo ao salvar). */
export function avisoTelefone(v: string | null | undefined): string {
  const d = (v ?? '').replace(/\D/g, '');
  if (!d || /^0[358]00\d{7}$/.test(d)) return '';
  const local = d.length > 11 && d.startsWith('55') ? d.slice(2) : d;
  return local.length === 10 || local.length === 11 ? '' : 'Falta número: use DDD + telefone, 10 ou 11 números. Ex.: (84) 3222-4455.';
}

/** O telefone que o paciente vê (tela Clínica): DDD + fixo de 8 dígitos, ou + celular de 9 que começa com 9.
 *  Mesma regra do servidor; '' = vazio ou certo. */
export function avisoTelefoneDaClinica(v: string | null | undefined): string {
  let d = (v ?? '').replace(/\D/g, '');
  if (!d || /^0[358]00\d{7}$/.test(d)) return '';
  if (d.length > 11 && d.startsWith('55')) d = d.slice(2);
  return /^[1-9][1-9](\d{8}|9\d{8})$/.test(d) ? ''
    : 'Use DDD + número: fixo com 8 dígitos, como (84) 3222-4455, ou celular com 9 começando em 9, como (84) 98888-7777.';
}

/** E-mail incompleto ('' = vazio ou completo). */
export function avisoEmail(v: string | null | undefined): string {
  const e = (v ?? '').trim();
  return !e || /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(e) ? '' : 'E-mail incompleto. Escreva como nome@exemplo.com.';
}

/** Número inteiro dentro da faixa ('' = certo): a frase diz a faixa. */
export function avisoFaixa(v: unknown, min: number, max: number, unidade: string): string {
  const n = v === null || v === undefined || v === '' ? NaN : Number(v);
  return Number.isInteger(n) && n >= min && n <= max ? '' : `Informe um número de ${min} a ${max} ${unidade}.`;
}

/** Dígito verificador de CPF/CNPJ (a mesma conta do servidor). */
function dv(d: string, n: number, peso: (i: number) => number) {
  let soma = 0;
  for (let i = 0; i < n; i++) soma += Number(d[i]) * peso(i);
  const resto = soma % 11;
  return resto < 2 ? 0 : 11 - resto;
}
function cpfValido(d: string) {
  return d.length === 11 && new Set(d).size > 1 && dv(d, 9, i => 10 - i) === Number(d[9]) && dv(d, 10, i => 11 - i) === Number(d[10]);
}
function cnpjValido(d: string) {
  const p1 = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2], p2 = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
  return d.length === 14 && new Set(d).size > 1 && dv(d, 12, i => p1[i]) === Number(d[12]) && dv(d, 13, i => p2[i]) === Number(d[13]);
}

/** A frase junto do campo de CPF ('' = vazio ou válido). Mesma regra do servidor: só avisa, quem decide é ele. */
export function avisoCpf(v: string | null | undefined): string {
  const d = (v ?? '').replace(/\D/g, '');
  if (!d) return '';
  if (d.length !== 11) return `O CPF tem 11 números (aqui há ${d.length}).`;
  return cpfValido(d) ? '' : 'CPF inválido: confira os números.';
}

/** A frase junto do campo de CPF ou CNPJ ('' = vazio ou válido). */
export function avisoDocumento(v: string | null | undefined): string {
  const d = (v ?? '').replace(/\D/g, '');
  if (!d) return '';
  if (d.length === 11) return cpfValido(d) ? '' : 'CPF inválido: confira os números.';
  if (d.length === 14) return cnpjValido(d) ? '' : 'CNPJ inválido: confira os números.';
  return `Use o CPF (11 números) ou o CNPJ (14 números). Aqui há ${d.length}.`;
}
