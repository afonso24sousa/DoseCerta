#!/usr/bin/env bash
# DoseCerta (G07) - Publica a versão enviada para /srv/dosecerta/app no ambiente de demonstração (Issue I040).
# Corre no servidor, chamado pelo workflow backend-cd depois do rsync de backend/ e deploy/azure/
# e da escrita do .env. Pode também ser executado à mão na VM: bash deploy/azure/publicar.sh
#
# Passos: SQL Server até ficar healthy; base de dados e utilizador da API (init-db.sql, idempotente);
# cópia de segurança «antes-de-publicar» e etiqueta da versão em funcionamento como anterior (I086);
# construção da imagem e arranque da API e do Caddy (a API aplica as migrações ao arrancar);
# limpeza das imagens antigas; cópia diária no cron (I086). A espera pelo /saude e os dados fictícios
# ficam no workflow.
set -euo pipefail
cd "$(dirname "$0")"

if [ ! -f .env ]; then
  echo "Falta o ficheiro $(pwd)/.env (ver .env.example)." >&2
  exit 1
fi
chmod 600 .env

# A palavra-passe do dosecerta_app passa ao sqlcmd pelo nome da variável (-e), nunca nos argumentos.
set -a
# shellcheck disable=SC1091
. ./.env
set +a

echo "1/6 SQL Server"
docker compose up -d --wait sqlserver

echo "2/6 Base de dados e utilizador da API (init-db.sql)"
docker compose exec -T -e DOSECERTA_APP_PASSWORD sqlserver sh -c \
  'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -I -i /dosecerta/init-db.sql'

echo "3/6 Cópia de segurança e versão anterior (I086)"
# shellcheck source=imagem-api.sh
. ./imagem-api.sh
if [ -n "$(docker compose ps -a -q api 2>/dev/null)" ]; then
  bash ./copia-seguranca.sh antes-de-publicar
  # A imagem que está a funcionar fica guardada para repor-versao-anterior.sh; image prune não a apaga.
  # Se não for possível guardá-la, a publicação continua sem versão anterior (com aviso), em vez de parar.
  EM_FUNCIONAMENTO="$(imagem_api_em_funcionamento)"
  if [ -n "$EM_FUNCIONAMENTO" ] && docker tag "$EM_FUNCIONAMENTO" dosecerta-demo-api:anterior; then
    echo "Versão anterior guardada: dosecerta-demo-api:anterior = $EM_FUNCIONAMENTO"
  else
    echo "::warning::Não foi possível guardar a versão em funcionamento como dosecerta-demo-api:anterior; a publicação continua sem versão anterior nova." >&2
  fi
else
  echo "Primeira publicação nesta instância: sem cópia nem versão anterior."
fi

echo "4/6 Construção e arranque da API e do Caddy"
docker compose up -d --build --remove-orphans

echo "5/6 Limpeza de imagens antigas"
docker image prune -f

echo "6/6 Cópia de segurança diária no cron do utilizador (03:30 UTC, I086)"
PASTA_COPIAS="${PASTA_COPIAS:-/srv/dosecerta/copias}"
mkdir -p "$PASTA_COPIAS"
LINHA_CRON="30 3 * * * cd $(pwd) && bash copia-seguranca.sh diaria >> $PASTA_COPIAS/registo.log 2>&1"
if command -v crontab >/dev/null 2>&1; then
  { crontab -l 2>/dev/null | grep -v 'copia-seguranca.sh' || true; echo "$LINHA_CRON"; } | crontab -
  crontab -l | grep 'copia-seguranca.sh'
else
  echo "::warning::Sem crontab no servidor: a cópia diária não ficou agendada." >&2
fi

docker compose ps
