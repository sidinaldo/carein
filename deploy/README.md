# Deploy do CareIn

VPS única, Docker Compose, entrada só pelo Cloudflare Tunnel (mesmo arranjo do Nexora, com tudo
próprio: rede, volumes, banco e segredos).

| parte | onde |
|---|---|
| API .NET | VPS, atrás do Tunnel → `carein-api.softioconsultoria.com.br` (Service `HTTP` → `carein-api:8080`) |
| Postgres 17, backup | a mesma VPS, **sem porta publicada** |
| Evolution (Fase 1) | entra aqui, sem hostname público |

## Do zero

```bash
cp deploy/.env.example deploy/.env      # preencha: openssl rand -hex 32 / -base64 32
./deploy/deploy.sh
```

O `deploy.sh` faz: build → banco de pé → **migrations** (geradas na hora a partir do código) → sobe
API e backup → espera o `/health` → **um backup agora e o ensaio de restauração**. O deploy só termina
verde se o backup restaurar.

Sem `CLOUDFLARE_TUNNEL_TOKEN` ele sobe tudo menos a borda (útil para ensaiar numa máquina qualquer).

## Criar uma clínica

```bash
./deploy/criar-clinica.sh "Clínica Bem Estar" clinica-bem-estar "Maria Souza" maria@clinica.com.br
```

## Backup

- A cada 6 h (cron no contêiner `carein_backup`), `pg_dump` cifrado no fluxo com `BACKUP_SENHA`.
- Cópia local de 2 dias no volume `carein_backup_local`; com `R2_*` preenchido, sobe para o R2.
  Retenção no R2 é regra de ciclo de vida do bucket (14 dias); a credencial deve ser só de escrita.
- Ensaiar quando quiser: `docker compose --env-file deploy/.env -f deploy/docker-compose.yml exec backup ensaiar-restauracao.sh`
  (restaura o dump mais novo em `carein_ensaio`, compara migrations e contagens com a produção,
  confere o gatilho da trilha e apaga o ensaio).
- Restaurar a produção: pare a API (`docker compose stop api`) e rode
  `restore.sh /tmp/backup/<arquivo>.dump.enc carein` dentro do contêiner de backup.

⚠️ Guarde `BACKUP_SENHA` e `SEGREDOS_CHAVE_CIFRA` no gerenciador de senhas: sem elas o backup não volta.

## Trocar senha do banco depois do primeiro boot

O init do Postgres só roda com o volume vazio. Depois, é `ALTER USER carein PASSWORD '...'` à mão
e atualizar o `.env`.
