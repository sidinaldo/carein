// Deixa uma clínica fictícia com uma importação de contatos já feita e em uso, para testar repetir e desfazer.
// Só para o ambiente de teste. Pode rodar de novo: quem já é paciente não duplica.
//   API=http://localhost:5082 EMAIL=dono@... SENHA=... node deploy/dev/popular-contatos.mjs
const { API = 'http://localhost:5082', EMAIL, SENHA } = process.env;
if (!EMAIL || !SENHA) { console.error('Informe EMAIL e SENHA do dono.'); process.exit(1); }

let token;
async function chamar(metodo, rota, corpo) {
  const r = await fetch(API + rota, { method: metodo, headers: { 'content-type': 'application/json', ...(token && { authorization: `Bearer ${token}` }) }, body: corpo && JSON.stringify(corpo) });
  const texto = await r.text();
  if (!r.ok) throw new Error(`${metodo} ${rota}: ${r.status} ${texto.slice(0, 300)}`);
  return texto ? JSON.parse(texto) : null;
}
({ token } = await chamar('POST', '/api/auth/login', { email: EMAIL, senha: SENHA }));

if (!(await chamar('GET', '/api/profissionais')).length)
  await chamar('POST', '/api/implantacao/quem-atende', { linhas: [{ nome: 'Dra. Marina Teles', duracao: '30', acesso: 'sem' }] });
const semana = await chamar('GET', '/api/implantacao/semana');
const semHorario = semana.profissionais.filter(p => !p.turnos.length);
if (semHorario.length) await chamar('PUT', '/api/implantacao/semana', { turnos: semana.turnos, profissionais: semHorario.map(p => ({ profissionalId: p.id })) });

const nomes = ['Alice Bandeira', 'Bento Carvalho', 'Cecília Dantas', 'Davi Esteves', 'Elisa Fontes', 'Fábio Guerra', 'Gilda Horta', 'Hugo Inácio'];
const linhas = nomes.map((nome, i) => ({ nome, telefone: `(84) 90000-10${10 + i}`, lembrete: ['sim', 'sim', '', 'nao'][i % 4], incluir: true }));
const r = await chamar('POST', '/api/contatos/importar', { linhas, dddPadrao: '84', origem: 'sistema_anterior', regra: 'marcados', confirmo: true, fonte: 'base-antiga.xlsx' });
console.log(`${r.criados} importados, ${r.jaCadastrados} já eram pacientes.`);

if (r.criados) {
  // Uma autorizada e uma sem autorização com consulta marcada: na agenda, só a primeira tem lembrete.
  const profissionalId = semana.profissionais[0].id;
  const dia = new Date(Date.now() + 7 * 864e5);
  while ([0, 6].includes(dia.getDay())) dia.setDate(dia.getDate() + 1);
  const data = dia.toISOString().slice(0, 10);
  for (const [nome, hora] of [[nomes[0], '09:00'], [nomes[2], '10:00']]) {
    const [p] = await chamar('GET', `/api/pacientes?busca=${encodeURIComponent(nome)}`);
    await chamar('POST', '/api/consultas', { profissionalId, pacienteId: p.id, inicio: `${data}T${hora}`, forcarEncaixe: true });
  }
  console.log(`Consultas de ${nomes[0]} e ${nomes[2]} em ${data}.`);
}
