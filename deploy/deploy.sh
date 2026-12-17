#!/usr/bin/env bash
#
# Sobe ou atualiza a produção: build, banco, migrations, API, saúde e um backup com ensaio de
# restauração. Roda de qualquer diretório.

set -euo pipefail

cd "$(dirname "$0")"
[ -f .env ] || { echo "ERRO: falta deploy/.env (copie de .env.example)." >&2; exit 1; }
set -a; . ./.env; set +a

COMPOSE="docker compose --env-file .env"
if [ -n "${CLOUDFLARE_TUNNEL_TOKEN:-}" ]; then
    COMPOSE="$COMPOSE --profile borda"
else
    echo "AVISO: CLOUDFLARE_TUNNEL_TOKEN vazio — subindo SEM a borda (nada fica acessível de fora)." >&2
fi

echo "== 1/6 build =="
$COMPOSE build

echo "== 2/6 banco de pé =="
$COMPOSE up -d db
$COMPOSE exec -T db sh -c 'until pg_isready -U postgres -q; do sleep 1; done'

echo "== 3/6 migrations =="
./migrate.sh

echo "== 4/6 subindo o resto =="
$COMPOSE up -d --remove-orphans

echo "== 5/6 esperando a API responder =="
# Espera o /health de verdade (a imagem da API não traz curl; usamos a do curl na mesma rede).
NO_AR=nao
for i in $(seq 1 45); do
    if docker run --rm --network carein_borda curlimages/curl:8.11.1 \
           -fsS --max-time 5 http://carein-api:8080/health > /dev/null 2>&1; then
        echo "API respondendo depois de $(( i * 2 ))s."
        NO_AR=sim
        break
    fi
    sleep 2
done
if [ "$NO_AR" = nao ]; then
    echo "ERRO: a API não respondeu em 90s. Log:" >&2
    $COMPOSE logs --tail 60 api >&2
    exit 1
fi

echo "== 6/6 backup agora + ensaio de restauração =="
# Um deploy só termina com um backup que RESTAURA. Se falhar, o sistema está no ar, mas o deploy
# sai com erro para ninguém achar que está tudo bem.
$COMPOSE exec -T backup backup.sh
$COMPOSE exec -T backup ensaiar-restauracao.sh

docker image prune -f > /dev/null
echo "Deploy concluído."
