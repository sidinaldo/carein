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
