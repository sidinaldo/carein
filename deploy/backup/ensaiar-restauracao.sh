#!/usr/bin/env bash
#
# O ENSAIO: pega o dump mais novo, restaura num database DESCARTÁVEL e confere que ele tem o
# schema e os dados da produção. Backup que nunca foi restaurado é um arquivo, não um backup.
#
#   docker compose exec backup ensaiar-restauracao.sh            # o dump mais novo
#   docker compose exec backup ensaiar-restauracao.sh <arquivo>   # um dump específico
#
# Não toca no database `carein`: só lê dele para comparar.

set -euo pipefail

DESTINO_BACKUP="${DESTINO_BACKUP:-/tmp/backup}"
ENSAIO=carein_ensaio
# O nome carrega a data (carein-AAAA-MM-DD-HHMMSS), então a ordem alfabética é a cronológica.
ARQUIVO="${1:-$(find "$DESTINO_BACKUP" -maxdepth 1 -name 'carein-*.dump.enc' 2>/dev/null | sort | tail -1)}"
[ -n "$ARQUIVO" ] || { echo "ERRO: nenhum dump em $DESTINO_BACKUP. Rode backup.sh antes." >&2; exit 1; }

export PGPASSWORD="${POSTGRES_PASSWORD:?}"
export PGHOST="${PGHOST:-db}"
export PGUSER="${PGUSER:-postgres}"

restore.sh "$ARQUIVO" "$ENSAIO"
trap 'psql -q -d postgres -c "DROP DATABASE IF EXISTS carein_ensaio WITH (FORCE)" || true' EXIT

contar() { psql -X -A -t -v ON_ERROR_STOP=1 -d "$1" -c "$2"; }

FALHOU=0
echo "-- migrations"
SQL_MIG="SELECT string_agg(\"MigrationId\", ',' ORDER BY \"MigrationId\") FROM \"__EFMigrationsHistory\""
MIG_PROD=$(contar carein "$SQL_MIG")
MIG_ENSAIO=$(contar "$ENSAIO" "$SQL_MIG")
echo "   produção: $MIG_PROD"
echo "   ensaio:   $MIG_ENSAIO"
[ -n "$MIG_ENSAIO" ] || { echo "   ERRO: o restaurado não tem migration nenhuma." >&2; FALHOU=1; }
# O restaurado pode estar ATRÁS da produção (um deploy aplicou migration depois do dump), nunca à frente.
case "$MIG_PROD" in "$MIG_ENSAIO"*) ;; *) echo "   ERRO: migrations do restaurado não batem com a produção." >&2; FALHOU=1;; esac

# Os dados do restaurado não podem ser MAIS que os da produção (o dump é do passado), e numa
# instalação em uso não podem ser zero.
for tabela in clinicas usuarios eventos_acesso; do
    prod=$(contar carein "SELECT count(*) FROM $tabela")
    ensaio=$(contar "$ENSAIO" "SELECT count(*) FROM $tabela")
    echo "-- $tabela: produção $prod, restaurado $ensaio"
    if [ "$ensaio" -gt "$prod" ]; then echo "   ERRO: restaurado tem mais linhas que a produção." >&2; FALHOU=1; fi
    if [ "$prod" -gt 0 ] && [ "$ensaio" -eq 0 ]; then echo "   ERRO: produção tem dados e o restaurado não." >&2; FALHOU=1; fi
done

# O gatilho da trilha volta junto (sem ele, a trilha restaurada aceitaria adulteração).
gatilho=$(contar "$ENSAIO" "SELECT count(*) FROM pg_trigger WHERE tgname = 'tg_eventos_acesso_somente_insercao'")
echo "-- gatilho da trilha: $gatilho"
[ "$gatilho" = "1" ] || { echo "   ERRO: o gatilho da trilha não voltou." >&2; FALHOU=1; }

# ------------------------------------------------------------------ a Evolution (bloco 6)
# O dump dela é do MESMO momento (mesmo carimbo no nome). Restaura num database descartável e
# confere que a tabela das instâncias voltou; a sessão tem de abrir e listar.
CARIMBO=$(basename "$ARQUIVO" .dump.enc); CARIMBO=${CARIMBO#carein-}
DUMP_EVO="$(dirname "$ARQUIVO")/evolution-$CARIMBO.dump.enc"
if [ -f "$DUMP_EVO" ]; then
    trap 'psql -q -d postgres -c "DROP DATABASE IF EXISTS carein_ensaio WITH (FORCE)" || true; psql -q -d postgres -c "DROP DATABASE IF EXISTS evolution_ensaio WITH (FORCE)" || true' EXIT
    DONO_DESTINO=evolution restore.sh "$DUMP_EVO" evolution_ensaio
    prod=$(contar evolution "SELECT count(*) FROM \"Instance\"")
    ensaio=$(contar evolution_ensaio "SELECT count(*) FROM \"Instance\"")
    echo "-- evolution.Instance: produção $prod, restaurado $ensaio"
    if [ "$ensaio" -gt "$prod" ]; then echo "   ERRO: restaurado tem mais instâncias que a produção." >&2; FALHOU=1; fi
    if [ "$prod" -gt 0 ] && [ "$ensaio" -eq 0 ]; then echo "   ERRO: a Evolution tem instâncias e o restaurado não." >&2; FALHOU=1; fi
elif psql -X -A -t -d postgres -c "SELECT 1 FROM pg_database WHERE datname='evolution'" | grep -q 1; then
    echo "   ERRO: existe o database evolution e não há dump dele junto de $ARQUIVO." >&2; FALHOU=1
fi

SESSOES_ENC="$(dirname "$ARQUIVO")/evolution-sessoes-$CARIMBO.tar.enc"
if [ -f "$SESSOES_ENC" ]; then
    n=$(openssl enc -d -aes-256-cbc -pbkdf2 -iter 200000 -pass env:BACKUP_SENHA -in "$SESSOES_ENC" | tar -tzf - | wc -l)
    echo "-- sessões da Evolution: $n entrada(s) no arquivo"
    [ "$n" -ge 1 ] || { echo "   ERRO: o arquivo de sessões não abre." >&2; FALHOU=1; }
fi

if [ "$FALHOU" -ne 0 ]; then
    echo; echo "ENSAIO FALHOU: o backup $ARQUIVO NÃO restaura como deveria." >&2
    exit 1
fi
echo; echo "Ensaio ok: $ARQUIVO restaura. (databases de ensaio apagados ao sair)"
