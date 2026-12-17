#!/bin/bash
#
# Database e usuário PRÓPRIOS da Evolution do CareIn (Fase 1, bloco 6), com CONNECT cruzado
# revogado: o usuário `evolution` não abre o database `carein`, e o `carein` não abre o `evolution`.
# Comprometer o contêiner da Evolution não pode dar acesso aos dados das clínicas.
#
# IDEMPOTENTE. Roda sozinho na primeira subida (volume vazio) e o `deploy.sh` o roda de novo a cada
# deploy — é assim que um banco criado ANTES do bloco 6 ganha o database da Evolution:
#
#   docker compose exec -T -e EVOLUTION_DB_PASSWORD db bash /docker-entrypoint-initdb.d/02-evolution.sh
#
# Senha trocada no .env? Este script a aplica (ALTER USER) na próxima execução.

set -euo pipefail

: "${EVOLUTION_DB_PASSWORD:?EVOLUTION_DB_PASSWORD não veio do .env}"
USUARIO="${POSTGRES_USER:-postgres}"

psql -v ON_ERROR_STOP=1 --username "$USUARIO" --dbname postgres -v senha="$EVOLUTION_DB_PASSWORD" <<-'EOSQL'
    SELECT format('CREATE USER evolution WITH PASSWORD %L', :'senha')
     WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'evolution') \gexec
    SELECT format('ALTER USER evolution WITH PASSWORD %L', :'senha') \gexec
    SELECT 'CREATE DATABASE evolution OWNER evolution'
     WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'evolution') \gexec
    REVOKE CONNECT ON DATABASE evolution FROM PUBLIC;
    GRANT CONNECT ON DATABASE evolution TO evolution;
EOSQL

# O cruzamento: o `carein` já nasce sem CONNECT público (01-banco.sh); aqui fica explícito.
psql -v ON_ERROR_STOP=1 --username "$USUARIO" --dbname postgres <<-'EOSQL'
    SELECT 'REVOKE CONNECT ON DATABASE carein FROM evolution'
     WHERE EXISTS (SELECT 1 FROM pg_database WHERE datname = 'carein') \gexec
    SELECT 'REVOKE CONNECT ON DATABASE evolution FROM carein'
     WHERE EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'carein') \gexec
EOSQL

psql -v ON_ERROR_STOP=1 --username "$USUARIO" --dbname evolution <<-'EOSQL'
    REVOKE ALL ON SCHEMA public FROM PUBLIC;
    GRANT ALL ON SCHEMA public TO evolution;
EOSQL

echo "Database evolution pronto."
