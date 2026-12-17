#!/usr/bin/env bash
#
# Backup do CareIn — os databases (`carein` e `evolution`) e a sessão da Evolution, cifrados no
# fluxo, com cópia opcional fora da máquina (R2).
#
# ⚠️ CIFRADO: o dump tem dado de paciente (a partir da Fase 2) e, na Fase 4, prontuário. Um dump em
#    claro num bucket é o pior vazamento que este sistema pode ter.
# ⚠️ O SCRIPT NÃO APAGA NADA NO R2: a retenção é regra de ciclo de vida do bucket. Credencial que
#    apaga backup é credencial que um invasor usa para apagar backup.
# ⚠️ A SESSÃO DA EVOLUTION É CREDENCIAL: com ela alguém fala pelo número da clínica. Vai cifrada
#    como o resto, e o volume é montado SÓ LEITURA neste contêiner.
# As MÍDIAS RECEBIDAS (volume `carein_midias`) entram, cifradas (decisão do Muse: o exame que o
#    paciente mandou ontem não pode sumir numa restauração), com a MESMA retenção da aplicação:
#    só arquivos dos últimos MIDIA_RETENCAO_DIAS (30) dias vão para o arquivo.

set -euo pipefail

RETENCAO_LOCAL_DIAS="${RETENCAO_LOCAL_DIAS:-2}"
DESTINO="${DESTINO_BACKUP:-/tmp/backup}"
BANCOS="${BANCOS_BACKUP:-carein}"
SESSOES="${ORIGEM_SESSOES:-/origem/evolution_instances}"
MIDIAS="${ORIGEM_MIDIAS:-/origem/midias}"
MIDIA_RETENCAO_DIAS="${MIDIA_RETENCAO_DIAS:-30}"
PRONTUARIO="${ORIGEM_PRONTUARIO:-/origem/prontuario}"

: "${BACKUP_SENHA:?BACKUP_SENHA ausente — sem ela o backup sairia em claro}"
: "${POSTGRES_PASSWORD:?POSTGRES_PASSWORD ausente}"

export PGPASSWORD="$POSTGRES_PASSWORD"
export PGHOST="${PGHOST:-db}"
export PGUSER="${PGUSER:-postgres}"

D=$(date +%F-%H%M%S)
mkdir -p "$DESTINO"
GERADOS=()

# Cifra NO FLUXO: o dump nunca existe em claro no disco, nem se o script morrer no meio.
cifrar() { openssl enc -aes-256-cbc -pbkdf2 -iter 200000 -salt -pass env:BACKUP_SENHA; }

for BANCO in $BANCOS; do
    ARQUIVO="$DESTINO/$BANCO-$D.dump.enc"
    echo "[$(date +%T)] dump do database $BANCO"
    # `set -o pipefail`: pg_dump que falha derruba o script, não deixa um arquivo vazio para trás.
    pg_dump -Fc "$BANCO" | cifrar > "$ARQUIVO"

    # Dump sempre carrega o schema: minúsculo é sinal de erro que o pg_dump não reclamou.
    tamanho=$(stat -c%s "$ARQUIVO")
    if [ "$tamanho" -lt 256 ]; then
        echo "ERRO: $ARQUIVO tem $tamanho bytes — dump suspeito, nada foi apagado." >&2
        exit 1
    fi
    GERADOS+=("$ARQUIVO")
done

# A sessão da Evolution (só existe depois do primeiro QR lido).
if [ -d "$SESSOES" ]; then
    ARQUIVO="$DESTINO/evolution-sessoes-$D.tar.enc"
    echo "[$(date +%T)] sessões da Evolution"
    tar -C "$SESSOES" -czf - . | cifrar > "$ARQUIVO"
    GERADOS+=("$ARQUIVO")
fi

# As mídias recebidas: a lista sai do `find` com a retenção aplicada, e o `tar` lê dela. Sem
# arquivo nenhum na janela, o arquivo sai vazio mas existe (o ensaio confere que abre).
if [ -d "$MIDIAS" ]; then
    ARQUIVO="$DESTINO/midias-$D.tar.enc"
    LISTA=$(mktemp)
    ( cd "$MIDIAS" && find . -type f ! -name '.saude' -mtime "-$MIDIA_RETENCAO_DIAS" ) > "$LISTA"
    echo "[$(date +%T)] mídias recebidas: $(wc -l < "$LISTA") arquivo(s) dos últimos $MIDIA_RETENCAO_DIAS dias"
    tar -C "$MIDIAS" -czf - -T "$LISTA" | cifrar > "$ARQUIVO"
    rm -f "$LISTA"
    GERADOS+=("$ARQUIVO")
fi

# Os documentos do prontuário: INTEIROS, sem janela (retenção de 20 anos). Já estão cifrados pela
# chave da clínica; o backup cifra de novo. Restaure com restaurar-midias.sh apontando o volume
# carein_prontuario. ⚠️ Sem a PRONTUARIO_CHAVE_MESTRA, o que volta não abre.
if [ -d "$PRONTUARIO" ]; then
    ARQUIVO="$DESTINO/prontuario-$D.tar.enc"
    echo "[$(date +%T)] documentos do prontuário: $(find "$PRONTUARIO" -type f ! -name '*.parcial' | wc -l) arquivo(s)"
    tar -C "$PRONTUARIO" --exclude='*.parcial' -czf - . | cifrar > "$ARQUIVO"
    GERADOS+=("$ARQUIVO")
fi

if [ -n "${R2_BUCKET_BACKUP:-}" ]; then
    echo "[$(date +%T)] enviando para o R2"
    export RCLONE_CONFIG_R2_TYPE=s3
    export RCLONE_CONFIG_R2_PROVIDER=Cloudflare
    export RCLONE_CONFIG_R2_ACCESS_KEY_ID="${R2_ACCESS_KEY_ID:?}"
    export RCLONE_CONFIG_R2_SECRET_ACCESS_KEY="${R2_SECRET_ACCESS_KEY:?}"
    export RCLONE_CONFIG_R2_ENDPOINT="https://${R2_ACCOUNT_ID:?}.r2.cloudflarestorage.com"
    export RCLONE_CONFIG_R2_REGION=auto
    for ARQUIVO in "${GERADOS[@]}"; do
        rclone copy "$ARQUIVO" "r2:${R2_BUCKET_BACKUP}/$(date +%Y/%m)/" --s3-no-check-bucket
    done
else
    echo "AVISO: R2_BUCKET_BACKUP vazio — a cópia existe SÓ NESTA MÁQUINA." >&2
fi

# Expurgo local só DEPOIS do envio.
find "$DESTINO" -maxdepth 1 \( -name '*.dump.enc' -o -name '*.tar.enc' \) -mtime "+$RETENCAO_LOCAL_DIAS" -delete

# Heartbeat por último: o monitor externo alerta pela AUSÊNCIA dele.
if [ -n "${BACKUP_PUSH_URL:-}" ]; then
    curl -fsS --max-time 10 "$BACKUP_PUSH_URL" > /dev/null || \
        echo "AVISO: heartbeat não foi entregue (o backup em si deu certo)." >&2
fi

for ARQUIVO in "${GERADOS[@]}"; do
    echo "[$(date +%T)] pronto: $ARQUIVO ($(stat -c%s "$ARQUIVO") bytes)"
done
