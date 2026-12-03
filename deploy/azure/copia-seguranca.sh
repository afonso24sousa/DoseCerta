#!/usr/bin/env bash
# DoseCerta (G07) - Cópia de segurança da base de dados e dos documentos no ambiente de demonstração (Issue I086, RNF-045).
# Corre no servidor, na pasta deploy/azure: todos os dias pelo cron do utilizador da publicação (instalado por
# publicar.sh) e antes de cada publicação. Pode também ser executado à mão: bash deploy/azure/copia-seguranca.sh
#
# Uso: copia-seguranca.sh [diaria|antes-de-publicar|antes-de-repor|manual]   (por omissão: manual)
#
# Cada cópia fica numa pasta própria em $PASTA_COPIAS (por omissão /srv/dosecerta/copias), fora dos volumes do
# Docker, com:
#   dosecerta.bak.gz       BACKUP DATABASE completo (COPY_ONLY, CHECKSUM), verificado com RESTORE VERIFYONLY
#   documentos.tar.gz      a pasta dos documentos guardados pela API (fora da base de dados; RNF-045)
#   versao.txt             a imagem da API em funcionamento e o momento da cópia
#   SHA256SUMS             as somas de controlo dos ficheiros, verificadas na reposição
# A pasta só recebe o nome final depois de tudo estar escrito: uma cópia interrompida nunca parece completa.
#
# Retenção (RNF-045): as 7 cópias diárias mais recentes e as 3 mais recentes de cada outro tipo.
set -euo pipefail
cd "$(dirname "$0")"
# shellcheck source=imagem-api.sh
. ./imagem-api.sh

TIPO="${1:-manual}"
case "$TIPO" in
  diaria | antes-de-publicar | antes-de-repor | manual) ;;
  *) echo "Tipo de cópia desconhecido: $TIPO (diaria, antes-de-publicar, antes-de-repor ou manual)." >&2; exit 2 ;;
esac

PASTA_COPIAS="${PASTA_COPIAS:-/srv/dosecerta/copias}"
RETER_DIARIAS="${RETER_DIARIAS:-7}"
RETER_OUTRAS="${RETER_OUTRAS:-3}"

CARIMBO="$(date -u +%Y%m%dT%H%M%SZ)"
NOME="$CARIMBO-$TIPO"
PARCIAL="$PASTA_COPIAS/.$NOME.parcial"
FINAL="$PASTA_COPIAS/$NOME"
BAK_CONTENTOR="/var/opt/mssql/copias/dosecerta-$CARIMBO.bak"

# sqlcmd dentro do contentor, com o sa; a palavra-passe vem do ambiente do contentor, nunca dos argumentos.
sqlcmd_sa() {
  docker compose exec -T sqlserver sh -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -I "$@"' \
    sqlcmd "$@"
}

limpar() {
  rm -rf "$PARCIAL"
  docker compose exec -T sqlserver rm -f "$BAK_CONTENTOR" >/dev/null 2>&1 || true
}
trap limpar EXIT

umask 077
mkdir -p "$PASTA_COPIAS"
rm -rf "$PARCIAL"
mkdir "$PARCIAL"

echo "1/4 Base de dados (BACKUP DATABASE e RESTORE VERIFYONLY)"
docker compose exec -T sqlserver mkdir -p /var/opt/mssql/copias
sqlcmd_sa -Q "BACKUP DATABASE [DoseCerta] TO DISK = N'$BAK_CONTENTOR' WITH COPY_ONLY, CHECKSUM, INIT, NAME = N'DoseCerta $NOME';
RESTORE VERIFYONLY FROM DISK = N'$BAK_CONTENTOR' WITH CHECKSUM;"
# Sai pelo stdout do contentor: o ficheiro fica com o dono e as permissões de quem corre o script (umask 077).
docker compose exec -T sqlserver cat "$BAK_CONTENTOR" | gzip -6 > "$PARCIAL/dosecerta.bak.gz"
docker compose exec -T sqlserver rm -f "$BAK_CONTENTOR"

echo "2/4 Documentos (volume /dados/documentos da API)"
# Num contentor temporário da imagem da API, como root e com o mesmo volume: lê todos os ficheiros, sejam quais
# forem o dono e as permissões que a API (utilizador APP_UID da imagem) lhes deu.
docker compose run --rm --no-deps -T -u 0 --entrypoint tar api \
  -czf - -C /dados/documentos . > "$PARCIAL/documentos.tar.gz"

echo "3/4 Versão e somas de controlo"
{
  echo "copia=$NOME"
  echo "momento_utc=$CARIMBO"
  echo "imagem_api=$(imagem_api_em_funcionamento)"
} > "$PARCIAL/versao.txt"
(cd "$PARCIAL" && sha256sum dosecerta.bak.gz documentos.tar.gz versao.txt > SHA256SUMS)
mv "$PARCIAL" "$FINAL"
echo "Cópia concluída: $FINAL ($(du -sh "$FINAL" | cut -f1))"

echo "4/4 Retenção: $RETER_DIARIAS diárias e $RETER_OUTRAS de cada outro tipo"
apagar_antigas() {
  local tipo="$1" reter="$2"
  # Os nomes começam pelo carimbo UTC: a ordem alfabética é a ordem cronológica.
  find "$PASTA_COPIAS" -mindepth 1 -maxdepth 1 -type d -name "*-$tipo" -printf '%f\n' \
    | sort -r | tail -n +"$((reter + 1))" \
    | while read -r antiga; do
        echo "Apagada: $antiga"
        rm -rf "${PASTA_COPIAS:?}/$antiga"
      done
}
apagar_antigas diaria "$RETER_DIARIAS"
apagar_antigas antes-de-publicar "$RETER_OUTRAS"
apagar_antigas manual "$RETER_OUTRAS"
apagar_antigas antes-de-repor "$RETER_OUTRAS"
