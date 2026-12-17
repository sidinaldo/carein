#!/usr/bin/env bash
#
# Restaura um dump cifrado num database.
#
#   restore.sh <arquivo.dump.enc> <database-destino>
#
# ⚠️ O destino é APAGADO e recriado. Para restaurar a produção, pare a API antes
#    (`docker compose stop api`) e restaure no database `carein`. Para ENSAIAR, use outro nome
#    — é o que o `ensaiar-restauracao.sh` faz.

set -euo pipefail

ARQUIVO="${1:?uso: restore.sh <arquivo.dump.enc> <database-destino>}"
DESTINO="${2:?uso: restore.sh <arquivo.dump.enc> <database-destino>}"
DONO="${DONO_DESTINO:-carein}"

: "${BACKUP_SENHA:?BACKUP_SENHA ausente}"
: "${POSTGRES_PASSWORD:?POSTGRES_PASSWORD ausente}"
[ -s "$ARQUIVO" ] || { echo "ERRO: $ARQUIVO não existe ou está vazio." >&2; exit 1; }
[[ "$DESTINO" =~ ^[a-z_][a-z0-9_]*$ ]] || { echo "ERRO: nome de database inválido: $DESTINO" >&2; exit 1; }

export PGPASSWORD="$POSTGRES_PASSWORD"
export PGHOST="${PGHOST:-db}"
export PGUSER="${PGUSER:-postgres}"

echo "[$(date +%T)] recriando o database $DESTINO"
psql -v ON_ERROR_STOP=1 -d postgres -q -c "DROP DATABASE IF EXISTS \"$DESTINO\" WITH (FORCE)"
psql -v ON_ERROR_STOP=1 -d postgres -q -c "CREATE DATABASE \"$DESTINO\" OWNER \"$DONO\""

echo "[$(date +%T)] restaurando $ARQUIVO"
# --no-owner + --role: as tabelas nascem do dono certo, não do superusuário.
openssl enc -d -aes-256-cbc -pbkdf2 -iter 200000 -pass env:BACKUP_SENHA -in "$ARQUIVO" \
    | pg_restore --exit-on-error --no-owner --role="$DONO" -d "$DESTINO"

echo "[$(date +%T)] restaurado em $DESTINO."
