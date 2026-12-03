#!/usr/bin/env bash
# DoseCerta (G07) - Repõe a base de dados e os documentos a partir de uma cópia de segurança (Issue I086, RNF-034).
# Corre no servidor, na pasta deploy/azure, com o .env da publicação. Serve também para uma instância nova:
# basta o .env, as pastas deploy/azure, backend/ e frontend-web/ (como deixa a publicação) e a pasta da cópia.
#
# Uso: repor-copia.sh <pasta da cópia | ultima> --confirmar
#   ultima       a cópia completa mais recente em $PASTA_COPIAS (por omissão /srv/dosecerta/copias)
#   --confirmar  obrigatório: a reposição substitui a base de dados e os documentos atuais
#
# Passos: verifica as somas de controlo; faz uma cópia «antes-de-repor» do estado atual (se houver base de dados);
# para a API; RESTORE DATABASE ... WITH REPLACE; volta a ligar o utilizador dosecerta_app ao login (init-db.sql);
# substitui os documentos; arranca a API e o Caddy (constrói as imagens que faltarem, numa instância nova).
# A API arranca com a imagem dosecerta-demo-api:latest: o repor-versao-anterior.sh troca as etiquetas antes de chamar
# este script, para arrancar já a versão anterior.
set -euo pipefail
cd "$(dirname "$0")"

PASTA_COPIAS="${PASTA_COPIAS:-/srv/dosecerta/copias}"
ORIGEM="${1:-}"
CONFIRMAR="${2:-}"

if [ -z "$ORIGEM" ] || [ "$CONFIRMAR" != "--confirmar" ]; then
  echo "Uso: $0 <pasta da cópia | ultima> --confirmar" >&2
  echo "Cópias disponíveis em $PASTA_COPIAS:" >&2
  ls -1 "$PASTA_COPIAS" 2>/dev/null | grep -v '^\.' >&2 || true
  exit 2
fi
if [ ! -f .env ]; then
  echo "Falta o ficheiro $(pwd)/.env (ver .env.example)." >&2
  exit 1
fi

if [ "$ORIGEM" = "ultima" ]; then
  ORIGEM="$(find "$PASTA_COPIAS" -mindepth 1 -maxdepth 1 -type d ! -name '.*' -printf '%f\n' | sort -r | head -n 1)"
  [ -n "$ORIGEM" ] || { echo "Não há cópias em $PASTA_COPIAS." >&2; exit 1; }
fi
case "$ORIGEM" in
  /*) COPIA="$ORIGEM" ;;
  *) COPIA="$PASTA_COPIAS/$ORIGEM" ;;
esac

echo "Cópia a repor: $COPIA"
cat "$COPIA/versao.txt"

echo "1/7 Somas de controlo"
(cd "$COPIA" && sha256sum -c SHA256SUMS)

set -a
# shellcheck disable=SC1091
. ./.env
set +a

sqlcmd_sa() {
  docker compose exec -T sqlserver sh -c \
    'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -I "$@"' \
    sqlcmd "$@"
}

BAK_CONTENTOR="/var/opt/mssql/copias/reposicao.bak"
trap 'docker compose exec -T sqlserver rm -f "$BAK_CONTENTOR" >/dev/null 2>&1 || true' EXIT

echo "2/7 SQL Server"
docker compose up -d --wait sqlserver

echo "3/7 Cópia do estado atual (antes-de-repor)"
EXISTE="$(sqlcmd_sa -h -1 -W -Q "SET NOCOUNT ON; SELECT CASE WHEN DB_ID(N'DoseCerta') IS NULL THEN 0 ELSE 1 END;" | tr -d '[:space:]')"
if [ "$EXISTE" = "1" ] && [ -n "$(docker compose images -q api 2>/dev/null)" ]; then
  bash ./copia-seguranca.sh antes-de-repor
else
  echo "Sem base de dados ou sem imagem da API (instância nova): não há estado atual a guardar."
fi

echo "4/7 Paragem da API"
docker compose stop api caddy || true

echo "5/7 Base de dados (RESTORE DATABASE ... WITH REPLACE)"
docker compose exec -T sqlserver mkdir -p /var/opt/mssql/copias
# Entra pelo stdin do contentor: o ficheiro fica com o dono do SQL Server (mssql), que o tem de ler.
gunzip -c "$COPIA/dosecerta.bak.gz" | docker compose exec -T sqlserver sh -c "cat > $BAK_CONTENTOR"
sqlcmd_sa -Q "IF DB_ID(N'DoseCerta') IS NOT NULL ALTER DATABASE [DoseCerta] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE [DoseCerta] FROM DISK = N'$BAK_CONTENTOR' WITH REPLACE, CHECKSUM, RECOVERY;
ALTER DATABASE [DoseCerta] SET MULTI_USER;"
# O utilizador dosecerta_app da cópia pode não corresponder ao login desta instância (SID diferente numa
# instância nova): o init-db.sql cria o login, se faltar, e volta a ligar o utilizador.
docker compose exec -T -e DOSECERTA_APP_PASSWORD sqlserver sh -c \
  'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -I -i /dosecerta/init-db.sql'

echo "6/7 Documentos (volume /dados/documentos da API)"
# Precisa da imagem da API: numa instância nova, constrói-a primeiro.
if [ -z "$(docker compose images -q api 2>/dev/null)" ] && ! docker image inspect dosecerta-demo-api >/dev/null 2>&1; then
  docker compose build api
fi
docker compose run --rm --no-deps -T -u 0 --entrypoint sh api -c \
  'find /dados/documentos -mindepth 1 -delete && tar -xzf - -C /dados/documentos && chown -R "$APP_UID:$APP_UID" /dados/documentos' \
  < "$COPIA/documentos.tar.gz"

echo "7/7 Arranque da API e do Caddy"
# Sem --no-build: as imagens existentes não são reconstruídas; numa instância nova constrói a do Caddy com o site (I040).
docker compose up -d api caddy
docker compose ps
echo "Reposição concluída a partir de $COPIA. Verificar: curl -s https://$DOMINIO/saude"
