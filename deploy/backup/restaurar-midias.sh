#!/usr/bin/env bash
#
# Devolve as mídias recebidas de um arquivo cifrado para o volume da API.
#
#   docker compose --env-file deploy/.env -f deploy/docker-compose.yml run --rm \
#       -v carein_midias:/restauro backup restaurar-midias.sh /tmp/backup/midias-<carimbo>.tar.enc
#
# ⚠️ Restaure as mídias do MESMO carimbo do dump do `carein`: as linhas da tabela `midias` apontam
#    para estes arquivos pela chave. Não apaga nada do destino; o que já existe é sobrescrito.
# Os arquivos voltam para o usuário `app` da imagem da API (uid 1654), que precisa escrevê-los.

set -euo pipefail

ARQUIVO="${1:?uso: restaurar-midias.sh <midias-*.tar.enc> [destino]}"
DESTINO="${2:-/restauro}"
DONO_UID="${DONO_MIDIAS_UID:-1654}"

: "${BACKUP_SENHA:?BACKUP_SENHA ausente}"
[ -s "$ARQUIVO" ] || { echo "ERRO: $ARQUIVO não existe ou está vazio." >&2; exit 1; }
[ -d "$DESTINO" ] || { echo "ERRO: $DESTINO não existe (monte o volume carein_midias nele)." >&2; exit 1; }

echo "[$(date +%T)] restaurando mídias em $DESTINO"
openssl enc -d -aes-256-cbc -pbkdf2 -iter 200000 -pass env:BACKUP_SENHA -in "$ARQUIVO" \
    | tar -xzf - -C "$DESTINO" --no-same-owner
chown -R "$DONO_UID:$DONO_UID" "$DESTINO"
# Só o dono lê: anexo de paciente não fica legível para outro usuário do contêiner.
chmod -R u=rwX,go= "$DESTINO"
echo "[$(date +%T)] $(find "$DESTINO" -type f | wc -l) arquivo(s) em $DESTINO."
