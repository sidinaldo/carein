/** Plural normal em português: "1 falta", "3 faltas" — nunca "falta(s)". */
export function plural(n: number, um: string, varios: string): string { return `${n} ${n === 1 ? um : varios}`; }
