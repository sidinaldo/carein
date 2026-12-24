// WhatsApp de mentira para testar o CareIn sem número real: responde como a Evolution, conecta sozinho
// 8 segundos depois de pedir o QR Code e guarda cada mensagem só na janela. Nada sai deste computador.
//   node deploy/dev/whatsapp-falso.mjs [porta]      (padrão 8099; na API: Evolution__BaseUrl=http://localhost:8099)
import { createServer } from 'node:http';

const porta = Number(process.argv[2] || 8099);
const instancias = new Map(); // nome -> { pedidoEm }. Reiniciou, esquece: a conexão pede o QR Code de novo.
const aviso = `<svg xmlns="http://www.w3.org/2000/svg" width="280" height="280"><rect width="280" height="280" fill="#fff"/>
<g fill="#16204a" font-family="sans-serif" text-anchor="middle"><text x="140" y="125" font-size="20" font-weight="700">WhatsApp de teste</text>
<text x="140" y="155" font-size="15">Conecta sozinho em 8 segundos</text></g></svg>`;

const estado = nome => {
  const i = instancias.get(nome);
  return i?.pedidoEm ? (Date.now() - i.pedidoEm > 8000 ? 'open' : 'connecting') : 'close';
};

createServer((req, res) => {
  let corpo = '';
  req.on('data', d => (corpo += d));
  req.on('end', () => {
    const url = new URL(req.url, 'http://x');
    const [grupo, acao, nomeNaRota] = url.pathname.split('/').filter(Boolean);
    const nome = decodeURIComponent(nomeNaRota || url.searchParams.get('instanceName') || '');
    const responder = (dados, codigo = 200) => {
      res.writeHead(codigo, { 'content-type': 'application/json' });
      res.end(JSON.stringify(dados));
    };
    if (acao !== 'connectionState') console.log(new Date().toLocaleTimeString('pt-BR'), req.method, url.pathname, corpo.slice(0, 600));

    if (grupo === 'instance' && acao === 'create') {
      instancias.set(JSON.parse(corpo).instanceName, {});
      return responder({ instance: { state: 'close' } }, 201);
    }
    if (acao === 'connect') {
      instancias.set(nome, { pedidoEm: Date.now() });
      return responder({ base64: `data:image/svg+xml;base64,${Buffer.from(aviso).toString('base64')}`, code: 'teste', pairingCode: url.searchParams.has('number') ? 'TEST-E123' : null, instance: { state: 'connecting' } });
    }
    if (acao === 'connectionState') {
      return instancias.has(nome)
        ? responder({ instance: { state: estado(nome) } }) : responder({ error: 'not found' }, 404);
    }
    if (acao === 'fetchInstances') return responder([{ name: nome, ownerJid: '5584900000000@s.whatsapp.net', profileName: 'WhatsApp de teste', connectionStatus: estado(nome) }]);
    if (acao === 'logout' || acao === 'delete') { instancias.set(nome, {}); return responder({ status: 'SUCCESS' }); }
    if (acao === 'whatsappNumbers') return responder(JSON.parse(corpo).numbers.map(n => ({ exists: true, jid: `${n}@s.whatsapp.net`, number: n })));
    responder({ key: { id: 'TESTE' + Date.now(), remoteJid: 'x@s.whatsapp.net', fromMe: true }, status: 'PENDING', messageTimestamp: Math.floor(Date.now() / 1000) });
  });
}).listen(porta, '127.0.0.1', () => console.log(`WhatsApp de teste em http://localhost:${porta}`));
