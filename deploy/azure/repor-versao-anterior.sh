#!/usr/bin/env bash
# DoseCerta (G07) - Repõe a versão anterior da API no ambiente de demonstração (Issue I086).
# Corre no servidor, na pasta deploy/azure. A publicação (publicar.sh) guarda a imagem que estava em funcionamento
# com a etiqueta dosecerta-demo-api:anterior antes de construir a nova; este script volta a pô-la a funcionar,
# sem construir nada.
#
# Uso: repor-versao-anterior.sh --confirmar [--com-copia <pasta da cópia>]
#   --com-copia  repõe também a base de dados e os documentos de uma cópia (por exemplo a «antes-de-publicar»
#                da publicação que se quer desfazer), quando a versão nova alterou o esquema de forma incompatível
#
# A reposição dura até à publicação seguinte: para a tornar definitiva, reverter o Pull Request na main.
set -euo pipefail
cd "$(dirname "$0")"

IMAGEM="dosecerta-demo-api"
[ "${1:-}" = "--confirmar" ] || { echo "Uso: $0 --confirmar [--com-copia <pasta da cópia>]" >&2; exit 2; }
COPIA=""
if [ "${2:-}" = "--com-copia" ]; then
  COPIA="${3:?Falta a pasta da cópia depois de --com-copia}"
fi

if ! docker image inspect "$IMAGEM:anterior" >/dev/null 2>&1; then
  echo "Não há versão anterior guardada ($IMAGEM:anterior): só existe depois de uma publicação com o publicar.sh da I086." >&2
  exit 1
fi

ATUAL="$(docker compose images -q api 2>/dev/null | head -n 1)"
ANTERIOR="$(docker image inspect -f '{{.Id}}' "$IMAGEM:anterior")"
echo "Imagem em funcionamento: ${ATUAL:-nenhuma}"
echo "Versão anterior:         $ANTERIOR"
if [ -n "$ATUAL" ] && [ "${ANTERIOR#sha256:}" = "${ATUAL#sha256:}" ]; then
  echo "A versão anterior já é a que está em funcionamento: nada a fazer."
  exit 0
fi

if [ -n "$COPIA" ]; then
  echo "1/3 Base de dados e documentos da cópia $COPIA"
  bash ./repor-copia.sh "$COPIA" --confirmar
else
  echo "1/3 Cópia do estado atual (antes-de-repor)"
  bash ./copia-seguranca.sh antes-de-repor
fi

echo "2/3 Etiquetas: a versão em funcionamento fica como $IMAGEM:revertida"
if [ -n "$ATUAL" ]; then
  docker tag "$ATUAL" "$IMAGEM:revertida"
fi
docker tag "$IMAGEM:anterior" "$IMAGEM:latest"

echo "3/3 Arranque da versão anterior (sem construir)"
docker compose up -d --no-build api caddy
docker compose ps
set -a
# shellcheck disable=SC1091
. ./.env
set +a
echo "Versão anterior em funcionamento. Verificar: curl -s https://$DOMINIO/saude"
