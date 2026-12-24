// Cria cinco clínicas fictícias, cada uma parada num ponto da implantação, pela própria API.
// Só para o ambiente de teste: a API precisa apontar para o whatsapp-falso.mjs.
//   API=http://localhost:5082 CHAVE_ADMIN=... SENHA=... node deploy/dev/popular-implantacao.mjs
// Na saída padrão sai o SQL que envelhece duas delas; os logins vão para a saída de erro.
const { API = 'http://localhost:5082', CHAVE_ADMIN, SENHA } = process.env;
if (!CHAVE_ADMIN || !SENHA) { console.error('Informe CHAVE_ADMIN e SENHA.'); process.exit(1); }
const marca = Date.now().toString(36).slice(-4);
const dormir = ms => new Promise(r => setTimeout(r, ms));

async function chamar(metodo, rota, corpo, cabecalhos = {}) {
  const r = await fetch(API + rota, { method: metodo, headers: { 'content-type': 'application/json', ...cabecalhos }, body: corpo && JSON.stringify(corpo) });
  const texto = await r.text();
  if (!r.ok) throw new Error(`${metodo} ${rota}: ${r.status} ${texto.slice(0, 300)}`);
  return texto ? JSON.parse(texto) : null;
}

async function criar(nome, slug, tipo, nomeDono, entrar = true) {
  const email = `dono.${slug}.${marca}@exemplo.local`;
  const c = await chamar('POST', '/api/admin/clinicas', { nome, slug: `${slug}-${marca}`, nomeDono, emailDono: email, tipo }, { 'X-Chave-Admin': CHAVE_ADMIN });
  console.error(`${nome}: ${email}${entrar ? '' : ' (convite ainda não aceito)'}`);
  if (!entrar) return { id: c.clinicaId };
  await chamar('POST', '/api/convite/aceitar', { token: c.conviteToken, senha: SENHA });
  const { token } = await chamar('POST', '/api/auth/login', { email, senha: SENHA });
  const eu = (metodo, rota, corpo) => chamar(metodo, rota, corpo, { authorization: `Bearer ${token}` });
  const { pendentes } = await eu('GET', '/api/legal/pendencias');
  if (pendentes.length) await eu('POST', '/api/legal/aceites', { documentoIds: pendentes.map(d => d.id) });
  return { id: c.clinicaId, eu };
}

async function telefone(eu, numero) {
  const c = await eu('GET', '/api/clinica');
  await eu('PUT', '/api/clinica', { nome: c.nome, fusoHorario: c.fusoHorario, telefone: numero });
}

async function semana(eu) {
  const s = await eu('GET', '/api/implantacao/semana');
  await eu('PUT', '/api/implantacao/semana', { turnos: s.turnos, profissionais: s.profissionais.map(p => ({ profissionalId: p.id })), feriadosNacionais: true });
}

async function whatsapp(eu) {
  const { id } = await eu('POST', '/api/conexoes', { nome: 'Recepção' });
  await eu('POST', `/api/conexoes/${id}/conectar`);
  for (let i = 0; i < 10; i++) { await dormir(2000); if ((await eu('GET', `/api/conexoes/${id}/status`)).conectado) return; }
  throw new Error('O WhatsApp de teste não conectou. O whatsapp-falso.mjs está rodando?');
}

// 1. Recém-criada, o dono já entrou: o percurso inteiro está por fazer.
await criar('Clínica Vida Plena', 'vida-plena', 'consultorio_medico', 'Helena Prado');

// 2. Quem atende pronto, com um convite por aceitar: falta aplicar a semana.
const sorriso = await criar('Sorriso do Vale', 'sorriso-do-vale', 'odontologia', 'Paulo Nery');
await telefone(sorriso.eu, '(84) 3222-4455');
await sorriso.eu('POST', '/api/implantacao/quem-atende', { linhas: [
  { nome: 'Dra. Rita Nogueira', especialidades: 'Ortodontia', registro: 'CRO 2210', duracao: '30', email: `rita.${marca}@exemplo.local`, acesso: 'convite', papel: 'medico' },
  { nome: 'Dr. Paulo Nery', especialidades: 'Clínica geral', registro: 'CRO 1180', duracao: '40', acesso: 'sem' },
  { nome: 'Dra. Sônia Brito', especialidades: 'Endodontia', duracao: '60', acesso: 'sem' }] });

// 3. Implantação concluída, com a consulta de teste ainda na agenda.
const equilibrio = await criar('Espaço Equilíbrio', 'espaco-equilibrio', 'psicologia', 'Lara Mota');
await telefone(equilibrio.eu, '(84) 3222-7788');
await equilibrio.eu('POST', '/api/implantacao/quem-atende', { linhas: [{ nome: 'Lara Mota', registro: 'CRP 4410', duracao: '50', acesso: 'meu' }] });
await semana(equilibrio.eu);
await whatsapp(equilibrio.eu);
await equilibrio.eu('POST', '/api/implantacao/teste', { telefone: '84999112233', enviarLembrete: false });

// 4. O dono nunca entrou.
const movimento = await criar('Movimento Fisio', 'movimento-fisio', 'fisioterapia', 'Igor Salles', false);

// 5. Parou no WhatsApp.
const nutrir = await criar('Nutrir Bem', 'nutrir-bem', 'nutricao', 'Júlia Moura');
await telefone(nutrir.eu, '(84) 3222-9900');
await nutrir.eu('POST', '/api/implantacao/quem-atende', { linhas: [{ nome: 'Júlia Moura', registro: 'CRN 3301', duracao: '40', acesso: 'meu' }] });
await semana(nutrir.eu);

// A trilha só recebe inserções: o passo conta do registro mais antigo, então basta inserir um com a data.
const ha = dias => `now() - interval '${dias} days'`;
console.log(`BEGIN;
UPDATE clinicas SET criado_em = ${ha(6)} WHERE id = ${movimento.id};
UPDATE tipos_consulta SET criado_em = ${ha(6)} WHERE clinica_id = ${movimento.id};
UPDATE clinicas SET criado_em = ${ha(4)} WHERE id = ${nutrir.id};
UPDATE tipos_consulta SET criado_em = ${ha(4)} WHERE clinica_id = ${nutrir.id};
UPDATE profissionais SET criado_em = ${ha(3)} WHERE clinica_id = ${nutrir.id};
INSERT INTO eventos_acesso (clinica_id, acao, quando) VALUES
  (${nutrir.id}, 'clinica_alterada', ${ha(4)}), (${nutrir.id}, 'grade_alterada', ${ha(3)});
COMMIT;`);
