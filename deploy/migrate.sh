#!/usr/bin/env bash
#
# Aplica as migrations no database `carein` (padrão do Nexora).
#
# ⚠️ GERA O SCRIPT NA HORA, dentro de um contêiner do SDK, a partir do código que está sendo
# implantado: não existe `.sql` commitado para envelhecer. Idempotente: reaplicar não faz nada.

set -euo pipefail

cd "$(dirname "$0")"
COMPOSE="docker compose --env-file .env"
set -a; . ./.env; set +a

RAIZ=$(cd .. && pwd)
SQL=$(mktemp); trap 'rm -f "$SQL"' EXIT
rm -f .migrations.sql

echo "Gerando o script a partir do código atual..."
# `dotnet tool restore`: a versão do dotnet-ef vem do manifesto do repositório.
docker run --rm -v "$RAIZ":/src -w /src mcr.microsoft.com/dotnet/sdk:10.0 sh -c 'set -e
    dotnet tool restore
    dotnet restore src/CareIn.Infra
    dotnet ef migrations script --idempotent \
        --project src/CareIn.Infra --startup-project src/CareIn.Infra \
        -o /src/deploy/.migrations.sql'

[ -s .migrations.sql ] || { echo "ERRO: o script de migration nao foi gerado." >&2; exit 1; }

# O `dotnet ef` grava com BOM, e o psql lê os três bytes como parte do primeiro comando.
sed '1s/^\xEF\xBB\xBF//' .migrations.sql > "$SQL"
rm -f .migrations.sql

echo "Aplicando ($(grep -c 'MigrationId' "$SQL" || true) verificações de migration)..."
# Como `carein`, e não como `postgres`: as tabelas nascem do dono certo.
$COMPOSE exec -T -e PGPASSWORD="${CAREIN_DB_PASSWORD:?}" db \
    psql -U carein -d carein -v ON_ERROR_STOP=1 -q < "$SQL"

echo "Migrations aplicadas."
