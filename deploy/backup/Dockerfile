# Backup do CareIn: pg_dump cifrado + envio opcional ao R2, num contêiner com cron.
#
# ⚠️ O cliente acompanha a versão do servidor: pg_dump MENOR que o servidor recusa rodar.
# Alpine 3.21 traz o cliente 17, que é o do `db`.
FROM alpine:3.21

RUN apk add --no-cache postgresql17-client rclone openssl curl tzdata bash

ENV TZ=America/Fortaleza

COPY backup.sh restore.sh ensaiar-restauracao.sh restaurar-midias.sh /usr/local/bin/
COPY crontab /etc/crontabs/root
RUN chmod +x /usr/local/bin/backup.sh /usr/local/bin/restore.sh /usr/local/bin/ensaiar-restauracao.sh /usr/local/bin/restaurar-midias.sh

CMD ["crond", "-f", "-d", "8"]
