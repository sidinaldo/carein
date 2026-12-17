#!/bin/bash
#
# Cria o database `carein` e o usuário `carein`, dono dele.
#
# ⚠️ RODA UMA VEZ SÓ: o entrypoint do Postgres executa `/docker-entrypoint-initdb.d/*` apenas com o
# volume VAZIO. Trocar senha depois é `ALTER USER ... PASSWORD ...` à mão (ver README).
#
# A Evolution (Fase 1) ganha database e usuário PRÓPRIOS aqui, com CONNECT cruzado revogado, como no
# Nexora — comprometer o contêiner dela não pode dar acesso aos dados das clínicas.

set -euo pipefail

: "${CAREIN_DB_PASSWORD:?CAREIN_DB_PASSWORD não veio do .env}"

# Senha por variável do psql (`:'nome'`), nunca interpolada no SQL: uma aspa na senha quebraria o
# CREATE USER e deixaria o cluster pela metade.
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres -v senha="$CAREIN_DB_PASSWORD" <<-EOSQL
    CREATE USER carein WITH PASSWORD :'senha';
    CREATE DATABASE carein OWNER carein;
    REVOKE CONNECT ON DATABASE carein FROM PUBLIC;
    GRANT CONNECT ON DATABASE carein TO carein;
EOSQL

# Desde o Postgres 15 o dono precisa de permissão explícita no schema public — sem isto a primeira
# migration falha com "permission denied for schema public".
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname carein <<-EOSQL
    REVOKE ALL ON SCHEMA public FROM PUBLIC;
    GRANT ALL ON SCHEMA public TO carein;
EOSQL

echo "Database carein criado."
