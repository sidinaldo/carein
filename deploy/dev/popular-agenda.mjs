// Prepara uma clínica fictícia para testar a importação da agenda: quem atende como nas planilhas de docs/exemplos,
// o tipo "Consulta" e os horários. Com IMPORTAR=1, deixa também uma importação feita, com os lembretes parados e uma
// consulta já confirmada, para conferir, liberar e desfazer. Só para o ambiente de teste. Pode rodar de novo.
//   API=http://localhost:5082 EMAIL=dono@... SENHA=... [IMPORTAR=1] node deploy/dev/popular-agenda.mjs
const { API = 'http://localhost:5082', EMAIL, SENHA, IMPORTAR } = process.env;
if (!EMAIL || !SENHA) { console.error('Informe EMAIL e SENHA do dono.'); process.exit(1); }

let token;
async function chamar(metodo, rota, corpo) {
  const r = await fetch(API + rota, { method: metodo, headers: { 'content-type': 'application/json', ...(token && { authorization: `Bearer ${token}` }) }, body: corpo && JSON.stringify(corpo) });
  const texto = await r.text();
  if (!r.ok) throw new Error(`${metodo} ${rota}: ${r.status} ${texto.slice(0, 300)}`);
  return texto ? JSON.parse(texto) : null;
}
({ token } = await chamar('POST', '/api/auth/login', { email: EMAIL, senha: SENHA }));

const turnos = [1, 2, 3, 4, 5].flatMap(diaSemana => [{ diaSemana, inicio: '08:00', fim: '12:00' }, { diaSemana, inicio: '14:00', fim: '18:00' }]);
const quem = [];
for (const nome of ['Dra. Marina Teles', 'Dr. Rui Paz']) {
  const id = (await chamar('GET', '/api/profissionais')).find(p => p.nome === nome)?.id
    ?? (await chamar('POST', '/api/profissionais', { nome, duracaoPadraoMinutos: 30 })).id;
  await chamar('PUT', `/api/profissionais/${id}/grade`, { turnos });
  quem.push(id);
}
if (!(await chamar('GET', '/api/tipos-consulta')).some(t => t.nome === 'Consulta')) await chamar('POST', '/api/tipos-consulta', { nome: 'Consulta', duracaoMinutos: 30 });
console.log('Pronta: Dra. Marina Teles e Dr. Rui Paz, segunda a sexta, 8h às 12h e 14h às 18h.');

if (IMPORTAR) {
  const dia = n => { const d = new Date(Date.now() + 14 * 864e5); while (n > 0 || [0, 6].includes(d.getDay())) { d.setDate(d.getDate() + 1); if (![0, 6].includes(d.getDay())) n--; } return d; };
  const br = d => d.toLocaleDateString('pt-BR');
  const nomes = ['Íris Fontoura', 'Jonas Meirelles', 'Kátia Prado', 'Leandro Sá', 'Mirela Assis', 'Norberto Luz', 'Olga Tavares', 'Paulo Viana', 'Quitéria Nóbrega', 'Raul Siqueira', 'Selma Torres', 'Túlio Xavier'];
  const linhas = nomes.map((paciente, i) => ({ paciente, telefone: i === 5 ? null : `(84) 90000-50${10 + i}`, data: br(dia(Math.floor(i / 4))), hora: ['08:00', '09:00', '10:30', '15:00'][i % 4],
    profissional: ['Marina', 'Rui'][i % 2], tipo: 'Consulta', aceitar: false, incluir: true }));
  const r = await chamar('POST', '/api/agenda-importada/importar', { linhas, dddPadrao: '84', regra: 'todos', confirmo: true, fonte: 'agenda-antiga.xlsx' });
  console.log(`${r.consultas} importadas, ${r.jaNaAgenda} já estavam na agenda.`);
  if (r.importacaoId) {
    const agenda = await chamar('GET', `/api/agenda-importada/importacoes/${r.importacaoId}`);
    const primeira = agenda.dias[0].consultas[0];
    await chamar('POST', `/api/consultas/${primeira.id}/estado`, { estado: 'confirmada' });
    console.log(`A de ${primeira.paciente} foi confirmada pela recepção: ao desfazer, ela fica.`);
  }
}
