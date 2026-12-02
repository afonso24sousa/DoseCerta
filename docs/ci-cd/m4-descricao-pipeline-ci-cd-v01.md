# DESCRIÇÃO DA PIPELINE CI/CD: PUBLICAÇÃO DO FRONTEND WEB

| Campo | Valor |
|---|---|
| Grupo | G07 |
| Projeto | DoseCerta |
| Milestone de Entrega | m4 |
| Versão | v01 |
| Issue | I040 (correção do ambiente de publicação) |
| Base | `m3-descricao-pipeline-ci-cd-v03.md` |

| Versão | Alterações |
|---|---|
| v01 | O site Angular passa a ser publicado no mesmo domínio da API, pelo workflow `backend-cd`. Este documento só descreve o que muda (secções 1 a 5). Tudo o resto, incluindo os quality gates, os segredos e a administração, continua como na v03 do m3 |

## 1. O que muda

Até agora o ambiente de demonstração só tinha a API. Passa a ter também o frontend web, no mesmo domínio e sem CORS (RNF-002):

| Endereço | Quem responde |
|---|---|
| `https://dosecerta.belgiumcentral.cloudapp.azure.com/` | Site Angular (ficheiros estáticos no Caddy) |
| `https://dosecerta.belgiumcentral.cloudapp.azure.com/api/...` | API (`/api/v1/...`, incluindo os documentos) |
| `https://dosecerta.belgiumcentral.cloudapp.azure.com/saude` | API (estado da aplicação e da base de dados) |

## 2. Ficheiros

| Ficheiro | Papel |
|---|---|
| `deploy/azure/Dockerfile.web` | Duas fases: `node:20` faz `npm ci` e `ng build --configuration production`; a imagem final `caddy:2` recebe o resultado em `/srv/web` |
| `deploy/azure/docker-compose.yml` | O serviço `caddy` passa a ser construído com o `Dockerfile.web` (contexto `frontend-web/`). Mantém as portas 80 e 443 e o volume `caddy-dados` (certificados) |
| `deploy/azure/Caddyfile` | `/api/*` e `/saude` seguem para `api:8080`. O resto é servido de `/srv/web`, com `try_files {path} /index.html` (as rotas do Angular, como `/fichas`, abrem o `index.html`). O HTTPS automático mantém-se |
| `frontend-web/src/environments/environment.ts` | Em produção a API usa o endereço relativo `/api/v1` (mesmo domínio). O desenvolvimento local fica igual |
| `.github/workflows/backend-cd.yml` | Também corre depois da `frontend-web-ci` verde na `main`; envia `frontend-web/` para o servidor |

## 3. Quando há publicação

O workflow `backend-cd` escuta agora `workflow_run` de duas pipelines: `backend-ci` e `frontend-web-ci`. A condição do job não muda (secção 10.2 do m3 v03): só publica se a execução terminou com sucesso, na `main`, e não veio de um Pull Request. Cada merge na `main` que altere `backend/**` ou `frontend-web/**` atualiza a API e o site. Mantêm-se `workflow_dispatch` (só na `main`) e `concurrency: backend-cd` sem cancelamento.

Quando um merge altera os dois lados, as duas pipelines terminam em momentos diferentes e há duas publicações seguidas. A segunda espera pela primeira e publica o mesmo estado da `main`, por isso o resultado final é o certo.

## 4. Processo de publicação

1. O workflow envia por `rsync` as pastas `backend/`, `frontend-web/` e `deploy/azure/` para `/srv/dosecerta/app` (sem `node_modules`, `dist`, `.angular`, `cypress`, `bin`, `obj`).
2. O `publicar.sh` corre `docker compose up -d --build`: constrói a API e a imagem web (o `ng build` corre dentro do Docker, na VM) e reinicia o que mudou.
3. O workflow espera que `/saude` responda `Saudavel` e aplica os dados fictícios (sem mudanças).

A primeira construção da imagem web na VM demora mais (descarrega o `node:20` e as dependências). As seguintes aproveitam a cache do Docker.

## 5. Verificação e falhas

- Verificar: abrir `https://dosecerta.belgiumcentral.cloudapp.azure.com/` (aparece a página de entrada), `/fichas` (também abre o site, sem erro 404) e `/saude` (resposta `Saudavel`).
- Se o `ng build` falhar na VM, o passo "Publicar no servidor" falha e a versão anterior do site e da API continua a servir. O erro aparece no log do passo.
- Se `/` devolver a API ou um erro, ver os logs do Caddy na VM: `docker compose logs caddy`.
- Os segredos não mudam: o site não leva nenhum segredo, só ficheiros estáticos.
