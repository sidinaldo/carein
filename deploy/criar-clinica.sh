#!/usr/bin/env bash
#
# Cria uma clínica e o dono dela, pela rota de administração, por DENTRO da rede (sem passar pela
# internet). A senha do dono é pedida no terminal e não fica no histórico.
#
#   ./criar-clinica.sh "Clínica Bem Estar" clinica-bem-estar "Maria Souza" maria@clinica.com.br

set -euo pipefail

cd "$(dirname "$0")"
set -a; . ./.env; set +a

NOME="${1:?uso: criar-clinica.sh <nome> <slug> <nome-do-dono> <email-do-dono>}"
SLUG="${2:?}"; DONO="${3:?}"; EMAIL="${4:?}"
read -r -s -p "Senha inicial do dono (mín. 10): " SENHA; echo

CORPO=$(docker run --rm -e NOME="$NOME" -e SLUG="$SLUG" -e DONO="$DONO" -e EMAIL="$EMAIL" -e SENHA="$SENHA" \
    python:3.12-alpine python -c 'import json,os;print(json.dumps({"nome":os.environ["NOME"],"slug":os.environ["SLUG"],"nomeDono":os.environ["DONO"],"emailDono":os.environ["EMAIL"],"senhaDono":os.environ["SENHA"]}))')

echo "$CORPO" | docker run --rm -i --network carein_borda curlimages/curl:8.11.1 \
    -sS -X POST http://carein-api:8080/api/admin/clinicas \
    -H "Content-Type: application/json" -H "X-Chave-Admin: ${CADASTRO_CHAVE_ADMIN:?}" --data-binary @-
echo
