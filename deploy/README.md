# Deploy do CareIn

VPS única, Docker Compose, entrada só pelo Cloudflare Tunnel (mesmo arranjo do Nexora, com tudo
próprio: rede, volumes, banco e segredos).

| parte | onde |
|---|---|
| API .NET | VPS, atrás do Tunnel → `carein-api.softioconsultoria.com.br` (Service `HTTP` → `carein-api:8080`) |
| Postgres 17, backup | a mesma VPS, **sem porta publicada** |
| Evolution v2.3.7 (WhatsApp por QR) | a mesma VPS, contêiner `carein-evolution`, **sem porta e sem hostname** |

## Do zero

```bash
cp deploy/.env.example deploy/.env      # preencha: openssl rand -hex 32 / -base64 32
./deploy/deploy.sh
```

O `deploy.sh` faz: build → banco de pé → **migrations** (geradas na hora a partir do código) → sobe
API e backup → espera o `/health` → **um backup agora e o ensaio de restauração**. O deploy só termina
verde se o backup restaurar.

Sem `CLOUDFLARE_TUNNEL_TOKEN` ele sobe tudo menos a borda (útil para ensaiar numa máquina qualquer).

## A Evolution (WhatsApp por QR)

- **Versão fixada** pela tag e pelo digest (`evoapicloud/evolution-api:v2.3.7@sha256:1bd8…`). Nunca
  `latest`. Subir a versão é decisão: trocar a linha, ler o QR num número de teste, receber e enviar
  uma mensagem, conferir o ACK — e só então o deploy.
- **Rede**: só na `carein_interna`, com a API e o banco. O `cloudflared` não está nela, então o painel
  da Evolution (`/manager`) não tem caminho de fora, nem com um hostname errado no Tunnel. Não crie
  hostname para ela e não publique porta.
- **Chave** (`EVOLUTION_API_KEY`): só no `.env`, no contêiner dela e no da API. O painel do CareIn
  nunca a vê; o QR chega à clínica pela API.
- **Webhook**: global, para `http://carein-api:8080/api/webhook/evolution?token=…`, só os eventos que
  o CareIn trata (mensagem, ACK, conexão). O segredo é conferido antes de ler o corpo.
- **Retenção curta**: a Evolution guarda só a sessão do número. Mensagem, contato, conversa e
  histórico não ficam nela (`DATABASE_SAVE_DATA_*` desligados); telemetria desligada.
- **Banco próprio**: database e usuário `evolution`, criados pelo `postgres/init/02-evolution.sh`
  (idempotente; o `deploy.sh` roda de novo a cada deploy), com `CONNECT` cruzado revogado.
- **Backup**: o database `evolution` e a sessão (`carein_evolution_instances`, montado só leitura) vão
  cifrados com a mesma `BACKUP_SENHA`. A sessão é credencial do número: trate o backup como dado de
  saúde. As mídias recebidas (`carein_midias`) também entram, com a mesma retenção de 30 dias.
- **Prontuário (Fase 4)**: os documentos ficam em `carein_prontuario`, já cifrados pela chave da
  clínica, e entram INTEIROS no backup (retenção de 20 anos, nada se apaga). O conteúdo do banco e dos
  arquivos só abre com a `PRONTUARIO_CHAVE_MESTRA`, que fica no gerenciador de senhas SEPARADA do
  backup e da `SEGREDOS_CHAVE_CIFRA`. Restaurar documentos: `restaurar-midias.sh` com
  `-v carein_prontuario:/restauro` e o arquivo `prontuario-<carimbo>.tar.enc` do mesmo carimbo do dump.
- **Planos e cobrança (Fase 4)**: no piloto a cobrança fica DESLIGADA (`COBRANCA_LIGADA=false`); o
  webhook `/api/webhook/cobranca` responde 404. Gateway: Asaas, atrás de `IGatewayCobranca`. Ligar exige
  preço no plano, `ASAAS_CHAVE_API` (sandbox por padrão; produção só com aval do Sidinaldo) e
  `COBRANCA_SEGREDO_WEBHOOK`. No painel do Asaas, cadastre o webhook `https://<api>/api/webhook/cobranca`
  com esse mesmo token (cabeçalho `asaas-access-token`) e os eventos `PAYMENT_CREATED`,
  `PAYMENT_CONFIRMED` e `PAYMENT_RECEIVED`. O webhook responde 200 mesmo ao recusar um aviso (valor
  diferente do contratado, assinatura desconhecida), para o Asaas não pausar a fila; token errado = 401.
  A régua de cobrança (avisos de vencimento) e a NFS-e são configuradas na conta do Asaas.
- **Saúde**: o `/health` da API checa banco, Evolution e mídia. Evolution fora = `Degraded` (a API
  segue servindo; o deploy avisa). O motivo vai para o log, nunca para a resposta.
- **Log**: JSON, uma linha por evento. `whatsapp.envio` e `whatsapp.recebimento` trazem clínica,
  conexão, conversa e mensagem como campos — nunca telefone nem texto.
  Filtrar: `docker logs carein-api | grep '"EventId":4100'` (envio) ou `4200` (recebimento).

## Criar uma clínica

```bash
./deploy/criar-clinica.sh "Clínica Bem Estar" clinica-bem-estar "Maria Souza" maria@clinica.com.br
```

## Backup

- A cada 6 h (cron no contêiner `carein_backup`), `pg_dump` dos databases `carein` e `evolution`, um
  `tar` da sessão da Evolution e um das **mídias recebidas** (só as dos últimos `MIDIA_RETENCAO_DIAS`,
  30), todos cifrados no fluxo com `BACKUP_SENHA` e com o mesmo carimbo no nome.
- Cópia local de 2 dias no volume `carein_backup_local`; com `R2_*` preenchido, sobe para o R2.
  Retenção no R2 é regra de ciclo de vida do bucket (14 dias); a credencial deve ser só de escrita.
- Ensaiar quando quiser: `docker compose --env-file deploy/.env -f deploy/docker-compose.yml exec backup ensaiar-restauracao.sh`
  (restaura o dump mais novo em `carein_ensaio` e o da Evolution em `evolution_ensaio`, compara
  migrations e contagens com a produção, confere o gatilho da trilha, abre o arquivo de sessões,
  confere que todo anexo baixado do restaurado está no arquivo de mídias e apaga os ensaios).
- Restaurar a produção: pare a API (`docker compose stop api`) e rode
  `restore.sh /tmp/backup/<arquivo>.dump.enc carein` dentro do contêiner de backup. Depois, as mídias
  do MESMO carimbo:
  `docker compose --env-file deploy/.env -f deploy/docker-compose.yml run --rm -v carein_midias:/restauro backup restaurar-midias.sh /tmp/backup/midias-<carimbo>.tar.enc`

⚠️ Guarde `BACKUP_SENHA` e `SEGREDOS_CHAVE_CIFRA` no gerenciador de senhas: sem elas o backup não volta.

## Trocar senha do banco depois do primeiro boot

O init do Postgres só roda com o volume vazio. Depois, é `ALTER USER carein PASSWORD '...'` à mão
e atualizar o `.env`. A senha da Evolution é diferente: mude no `.env` e rode o `deploy.sh` (o
`02-evolution.sh` aplica a nova).
