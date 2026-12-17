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
# O database da Evolution: idempotente, e é o que leva um banco anterior ao bloco 6 até ele.
$COMPOSE exec -T db bash /docker-entrypoint-initdb.d/02-evolution.sh

echo "== 3/6 migrations =="
./migrate.sh

echo "== 4/6 subindo o resto =="
$COMPOSE up -d --remove-orphans

echo "== 5/6 esperando a API responder =="
# Espera o /health de verdade (a imagem da API não traz curl; usamos a do curl na mesma rede).
ESTADO=""
for i in $(seq 1 45); do
    ESTADO=$(docker run --rm --network carein_borda curlimages/curl:8.11.1 \
                 -fsS --max-time 5 http://carein-api:8080/health 2>/dev/null || true)
    if [ "$ESTADO" = Healthy ]; then
        echo "API saudável depois de $(( i * 2 ))s."
        break
    fi
    sleep 2
done
case "$ESTADO" in
    Healthy) ;;
    Degraded)
        # A API está no ar; o canal não (Evolution fora, ou anexo parado na fila). Não derruba o
        # deploy, mas não passa calado: o motivo está no log da API.
        echo "AVISO: a API está DEGRADADA. Veja: $COMPOSE logs --tail 60 api evolution" >&2 ;;
    *)
        echo "ERRO: a API não respondeu em 90s. Log:" >&2
        $COMPOSE logs --tail 60 api evolution >&2
        exit 1 ;;
esac

echo "== 6/6 backup agora + ensaio de restauração =="
# Um deploy só termina com um backup que RESTAURA. Se falhar, o sistema está no ar, mas o deploy
# sai com erro para ninguém achar que está tudo bem.
$COMPOSE exec -T backup backup.sh
$COMPOSE exec -T backup ensaiar-restauracao.sh

docker image prune -f > /dev/null
echo "Deploy concluído."
