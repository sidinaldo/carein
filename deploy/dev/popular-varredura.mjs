// Completa a clínica criada por tools/CareIn.DadosDeTeste com o que a ferramenta não faz, para a varredura de telas:
// WhatsApp de teste, lembretes, lista de espera, TV, sala de espera de hoje, prontuário, pedidos da LGPD, textos
// legais de exemplo e uma troca de senha pelo link. Só para o ambiente de teste, com o whatsapp-falso.mjs no ar.
//   API=http://localhost:5082 DOMINIO=clinicamodelo.local SENHA=... [CHAVE_ADMIN=...] node deploy/dev/popular-varredura.mjs
// Entra com as contas dono, recepcao, recepcao2, bruno, carla e diego: rodar ANTES de abrir as janelas (sessão única).
// carla fica sem aceitar os termos (para ver a tela de aceite); diego troca a senha pelo link (para ver em Acessos).
const { API = 'http://localhost:5082', DOMINIO, SENHA, CHAVE_ADMIN } = process.env;
if (!DOMINIO || !SENHA) { console.error('Informe DOMINIO e SENHA.'); process.exit(1); }
const NAVEGADOR = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36';
const dormir = ms => new Promise(r => setTimeout(r, ms));

async function chamar(metodo, rota, corpo, cabecalhos = {}) {
  const formulario = corpo instanceof FormData;
  const r = await fetch(API + rota, { method: metodo, headers: { 'user-agent': NAVEGADOR, ...(!formulario && { 'content-type': 'application/json' }), ...cabecalhos },
    body: formulario ? corpo : corpo && JSON.stringify(corpo) });
  const texto = await r.text();
  if (!r.ok) throw new Error(`${metodo} ${rota}: ${r.status} ${texto.slice(0, 300)}`);
  return texto ? JSON.parse(texto) : null;
}

async function entrar(quem, senha = SENHA) {
  const { token } = await chamar('POST', '/api/auth/login', { email: `${quem}@${DOMINIO}`, senha });
  return (metodo, rota, corpo) => chamar(metodo, rota, corpo, { authorization: `Bearer ${token}` });
}

/** Uma parte que falha não impede as outras: o que faltou sai escrito no fim. */
const faltou = [];
async function parte(nome, fazer) {
  try { console.log(`${nome}: ${await fazer() ?? 'pronto'}`); } catch (e) { faltou.push(nome); console.error(`${nome}: FALHOU. ${e.message}`); }
}

if (CHAVE_ADMIN) await parte('Textos legais de exemplo', async () => {
  const admin = { 'X-Chave-Admin': CHAVE_ADMIN };
  if ((await chamar('GET', '/api/admin/documentos-legais', null, admin)).length) return 'já havia';
  for (const [tipo, titulo] of [['termos_uso', 'Termos de uso'], ['politica_privacidade', 'Política de privacidade'], ['contrato_operador', 'Contrato entre a clínica e o CareIn']])
    await chamar('POST', '/api/admin/documentos-legais', { tipo, titulo, versao: 'exemplo-1',
      conteudo: `Texto de exemplo, só para testar a tela. Não tem valor legal.\n\n${Array.from({ length: 6 }, (_, i) => `${i + 1}. Cláusula de exemplo\n\nAqui entra o texto definitivo de ${titulo.toLowerCase()}, revisado por quem responde pela parte legal.`).join('\n\n')}` }, admin);
});

const contas = {};
for (const quem of ['dono', 'recepcao', 'recepcao2', 'bruno', 'diego']) {
  const eu = contas[quem] = await entrar(quem);
  const { pendentes } = await eu('GET', '/api/legal/pendencias');
  if (pendentes.length) await eu('POST', '/api/legal/aceites', { documentoIds: pendentes.map(d => d.id) });
}
const { dono, recepcao, bruno } = contas;

await parte('Tipo de clínica', async () => void await dono('PUT', '/api/implantacao/modelo', { tipo: 'consultorio_medico', areas: [] }));

let conexaoId;
await parte('WhatsApp de teste', async () => {
  const atual = (await dono('GET', '/api/conexoes')).itens[0];
  conexaoId = atual?.id ?? (await dono('POST', '/api/conexoes', { nome: 'Recepção' })).id;
  if ((await dono('GET', `/api/conexoes/${conexaoId}/status`)).conectado) return 'já conectado';
  await dono('POST', `/api/conexoes/${conexaoId}/conectar`);
  for (let i = 0; i < 10; i++) { await dormir(2000); if ((await dono('GET', `/api/conexoes/${conexaoId}/status`)).conectado) return; }
  throw new Error('Não conectou. O whatsapp-falso.mjs está rodando?');
});
await parte('Lembretes', async () => void await dono('PUT', '/api/lembretes/configuracao', { ativo: true, vesperaAtivo: true, duasHorasAtivo: true, conexaoId, janelaInicio: '08:00', janelaFim: '20:00' }));
await parte('Lista de espera', async () => void await dono('PUT', '/api/lista-espera/configuracao', { ativo: true, prazoMinutos: 30, conexaoId }));

await parte('TV da recepção', async () => {
  if ((await dono('GET', '/api/paineis-tv')).some(t => t.ativo)) return 'já havia';
  await dono('POST', '/api/paineis-tv', { nome: 'Recepção' });
});

const minutos = hhmm => Number(hhmm.slice(0, 2)) * 60 + Number(hhmm.slice(3));
await parte('Sala de espera de hoje', async () => {
  const { data, agora, aChegar, naSala, emAtendimento } = await recepcao('GET', '/api/sala-de-espera');
  let chegaram = naSala.length;
  const distancia = c => Math.abs(minutos(c.inicio.slice(-5)) - minutos(agora.slice(-5)));
  const perto = aChegar.filter(c => c.podeCheckIn).sort((a, b) => distancia(a) - distancia(b));
  for (const c of perto.slice(0, Math.max(0, 4 - chegaram))) { await recepcao('POST', `/api/consultas/${c.consultaId}/check-in`); chegaram++; }
  if (!emAtendimento.length && chegaram) await recepcao('POST', `/api/consultas/${(await recepcao('GET', '/api/sala-de-espera')).naSala[0].consultaId}/chamar`);
  const s = await recepcao('GET', '/api/sala-de-espera');
  return `${data}: ${s.aChegar.length} a chegar, ${s.naSala.length} na sala, ${s.emAtendimento.length} em atendimento`;
});

await parte('Encarregado e pedidos da LGPD', async () => {
  await dono('PUT', '/api/lgpd/encarregado', { nome: 'Ana Souza', contato: `privacidade@${DOMINIO}` });
  if ((await dono('GET', '/api/lgpd/solicitacoes')).length) return 'já havia';
  const [a, b, c] = await recepcao('GET', '/api/pacientes');
  const pedir = (p, tipo, detalhe) => recepcao('POST', '/api/lgpd/solicitacoes', { pacienteId: p.id, nome: p.nome, contato: p.telefone ?? '(84) 90000-1234', canal: 'whatsapp', tipo, detalhe });
  await pedir(a, 'acesso', 'Quer uma cópia do que a clínica guarda.');
  await pedir(b, 'correcao', 'O e-mail está errado.');
  const feito = await pedir(c, 'informacao', 'Perguntou com quem os dados são compartilhados.');
  const id = feito?.id ?? (await dono('GET', '/api/lgpd/solicitacoes')).find(s => s.tipo === 'informacao').id;
  await dono('POST', `/api/lgpd/solicitacoes/${id}/concluir`, { atendida: true, resposta: 'Explicado por telefone.' });
});

await parte('Prontuário', async () => {
  const dia = n => new Date(Date.now() + n * 864e5).toISOString().slice(0, 10);
  const eu = await bruno('GET', '/api/auth/eu');
  const minhas = (await bruno('GET', `/api/consultas?de=${dia(-25)}&ate=${dia(0)}`)).filter(c => c.estado === 'atendida' && c.profissionalNome?.includes(eu.nome.split(' ').at(-1)));
  const pacientes = [...new Map(minhas.map(c => [c.pacienteId, c])).values()].slice(0, 3);
  if (!pacientes.length) throw new Error('Nenhuma consulta atendida deste profissional.');
  for (const [i, c] of pacientes.entries()) {
    const base = `/api/pacientes/${c.pacienteId}/prontuario`;
    if ((await bruno('GET', base)).registros.length) continue;
    const r = await bruno('POST', `${base}/registros`, { tipo: 'evolucao', consultaId: c.id, texto: 'Registro de exemplo. Paciente fictício, em bom estado geral, sem queixas novas. Orientado a manter o acompanhamento.' });
    if (i === 2) continue; // este fica em rascunho
    await bruno('POST', `${base}/registros/${r.id}/assinar`);
    if (i > 0) continue;
    await bruno('POST', `${base}/registros/${r.id}/adendos`, { texto: 'Adendo de exemplo: trouxe o exame pedido.' });
    const f = new FormData();
    f.set('tipo', 'exame'); f.set('descricao', 'Exame de exemplo');
    f.set('arquivo', new Blob(['%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj 3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF'], { type: 'application/pdf' }), 'exame.pdf');
    await bruno('POST', `${base}/documentos`, f);
  }
  return `pacientes ${pacientes.map(c => `${c.pacienteNome} (${c.pacienteId})`).join(', ')}`;
});

await parte('Troca de senha pelo link', async () => {
  const diego = (await dono('GET', '/api/equipe')).find(m => m.email === `diego@${DOMINIO}`);
  const { token } = await dono('POST', `/api/equipe/${diego.id}/nova-senha`);
  await chamar('POST', '/api/nova-senha/criar', { token, senha: SENHA });
  return `${diego.nome}: gerada pelo dono e usada; aparece em Acessos`;
});

await parte('Pedido de plano', async () => {
  const venda = await dono('GET', '/api/plano/venda');
  if (venda.pedido) return 'já havia';
  await dono('POST', '/api/plano/pedido', { planoId: venda.planos.find(p => p.cabe).id, observacao: 'Pedido de exemplo.' });
});

if (faltou.length) { console.error(`Faltou: ${faltou.join(', ')}.`); process.exit(1); }
