#!/usr/bin/env bash
# DoseCerta (G07) - Imagem da API em funcionamento (Issue I086). Incluído com «.» pelo publicar.sh, pelo
# repor-versao-anterior.sh e pelo copia-seguranca.sh, na pasta deploy/azure.
#
# imagem_api_em_funcionamento escreve o ID de uma imagem que existe localmente e que o docker tag aceita, ou nada
# se não houver contentor da API. Não usa o «docker compose images -q»: na VM de demonstração esse ID não
# corresponde a nenhuma imagem local («No such image: sha256:…», backend-cd n.º 19 de 2026-12-03).
# Ordem: a imagem do contentor da API (docker inspect do contentor); se essa não existir, a etiqueta
# dosecerta-demo-api:latest, com um aviso.

imagem_api_em_funcionamento() {
  local contentor imagem
  contentor="$(docker compose ps -a -q api 2>/dev/null | head -n 1)"
  [ -n "$contentor" ] || return 0
  imagem="$(docker inspect -f '{{.Image}}' "$contentor" 2>/dev/null || true)"
  if [ -n "$imagem" ] && docker image inspect "$imagem" >/dev/null 2>&1; then
    echo "$imagem"
  elif docker image inspect dosecerta-demo-api:latest >/dev/null 2>&1; then
    echo "Aviso: a imagem do contentor da API (${imagem:-desconhecida}) não existe localmente; uso dosecerta-demo-api:latest." >&2
    docker image inspect -f '{{.Id}}' dosecerta-demo-api:latest
  else
    echo "Aviso: não encontrei a imagem da API em funcionamento." >&2
  fi
}
