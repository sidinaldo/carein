#!/usr/bin/env bash
#
# Backup do CareIn — o database, cifrado no fluxo, com cópia opcional fora da máquina (R2).
#
# ⚠️ CIFRADO: o dump tem dado de paciente (a partir da Fase 2) e, na Fase 4, prontuário. Um dump em
#    claro num bucket é o pior vazamento que este sistema pode ter.
# ⚠️ O SCRIPT NÃO APAGA NADA NO R2: a retenção é regra de ciclo de vida do bucket. Credencial que
#    apaga backup é credencial que um invasor usa para apagar backup.
#
# Quando a Evolution chegar (Fase 1), o database dela e o volume de sessões entram aqui também.

set -euo pipefail

RETENCAO_LOCAL_DIAS="${RETENCAO_LOCAL_DIAS:-2}"
DESTINO="${DESTINO_BACKUP:-/tmp/backup}"
BANCO="${BANCO_BACKUP:-carein}"

: "${BACKUP_SENHA:?BACKUP_SENHA ausente — sem ela o backup sairia em claro}"
: "${POSTGRES_PASSWORD:?POSTGRES_PASSWORD ausente}"

export PGPASSWORD="$POSTGRES_PASSWORD"
export PGHOST="${PGHOST:-db}"
export PGUSER="${PGUSER:-postgres}"

D=$(date +%F-%H%M%S)
mkdir -p "$DESTINO"
ARQUIVO="$DESTINO/carein-$D.dump.enc"

# Cifra NO FLUXO: o dump nunca existe em claro no disco, nem se o script morrer no meio.
cifrar() { openssl enc -aes-256-cbc -pbkdf2 -iter 200000 -salt -pass env:BACKUP_SENHA; }

echo "[$(date +%T)] dump do database $BANCO"
pg_dump -Fc "$BANCO" | cifrar > "$ARQUIVO"

# Dump sempre carrega o schema: minúsculo é sinal de erro que o pg_dump não reclamou.
tamanho=$(stat -c%s "$ARQUIVO")
if [ "$tamanho" -lt 256 ]; then
    echo "ERRO: $ARQUIVO tem $tamanho bytes — dump suspeito, nada foi apagado." >&2
    exit 1
fi

if [ -n "${R2_BUCKET_BACKUP:-}" ]; then
    echo "[$(date +%T)] enviando para o R2"
    export RCLONE_CONFIG_R2_TYPE=s3
    export RCLONE_CONFIG_R2_PROVIDER=Cloudflare
    export RCLONE_CONFIG_R2_ACCESS_KEY_ID="${R2_ACCESS_KEY_ID:?}"
    export RCLONE_CONFIG_R2_SECRET_ACCESS_KEY="${R2_SECRET_ACCESS_KEY:?}"
    export RCLONE_CONFIG_R2_ENDPOINT="https://${R2_ACCOUNT_ID:?}.r2.cloudflarestorage.com"
    export RCLONE_CONFIG_R2_REGION=auto
    rclone copy "$ARQUIVO" "r2:${R2_BUCKET_BACKUP}/$(date +%Y/%m)/" --s3-no-check-bucket
else
    echo "AVISO: R2_BUCKET_BACKUP vazio — a cópia existe SÓ NESTA MÁQUINA." >&2
fi

# Expurgo local só DEPOIS do envio.
find "$DESTINO" -name 'carein-*.dump.enc' -mtime "+$RETENCAO_LOCAL_DIAS" -delete

# Heartbeat por último: o monitor externo alerta pela AUSÊNCIA dele.
if [ -n "${BACKUP_PUSH_URL:-}" ]; then
    curl -fsS --max-time 10 "$BACKUP_PUSH_URL" > /dev/null || \
        echo "AVISO: heartbeat não foi entregue (o backup em si deu certo)." >&2
fi

echo "[$(date +%T)] pronto: $ARQUIVO ($tamanho bytes)"
