# MANUAL DE INSTALAÇÃO E CONFIGURAÇÃO

| Campo | Valor |
|---|---|
| Grupo | G07 |
| Projeto | DoseCerta |
| Milestone de Entrega | m4 |
| Versão | v01 |
| Issue | I040 (correção do ambiente de publicação) |
| Base | `m3-manual-instalacao-configuracao-v01.md` |

| Versão | Alterações |
|---|---|
| v01 | Acrescenta a secção 1, "Ambiente de demonstração no Azure", com o site e a API. As instruções de instalação local do backend continuam as do m3 v01 |

## 1. Ambiente de demonstração no Azure

O ambiente de demonstração corre numa instância dedicada, só com dados fictícios, e o acesso à aplicação exige login.

| Elemento | Endereço |
|---|---|
| Site (frontend web) | https://dosecerta.belgiumcentral.cloudapp.azure.com/ |
| API | https://dosecerta.belgiumcentral.cloudapp.azure.com/api/v1 |
| Estado | https://dosecerta.belgiumcentral.cloudapp.azure.com/saude |

### 1.1 Como é publicado

Não é preciso instalar nada. Cada merge na `main` que passe a `backend-ci` ou a `frontend-web-ci` dispara o workflow `backend-cd`, que envia o código para a máquina virtual e reconstrói os contentores (SQL Server, API e Caddy com o site). Também se pode lançar à mão em *Actions > backend-cd > Run workflow*, na branch `main`. Detalhes em `docs/ci-cd/m4-descricao-pipeline-ci-cd-v01.md`.

### 1.2 Como verificar

1. Abrir `/saude`: deve responder `{"estado":"Saudavel","verificacoes":{"baseDados":"Saudavel"}}`.
2. Abrir `/`: aparece o site. Sem sessão iniciada, vai para a página de entrada.
3. Abrir diretamente `/fichas` (ou recarregar a página nessa rota): o site abre, sem erro 404.
4. Iniciar sessão com uma conta fictícia da secção 6.3 do manual m3. Os dados vêm da API em `/api/v1`.

### 1.3 Contas de teste

As contas fictícias (`ana@exemplo.pt`, `rui@exemplo.pt`, `joana@exemplo.pt`, `carlos@exemplo.pt`) estão descritas na secção 6.3 do manual m3. As palavras-passe não se repetem nem se guardam em ficheiros novos; ver a entrega de credenciais de avaliação.

### 1.4 Problemas comuns

| Sintoma | Causa provável | O que fazer |
|---|---|---|
| `/` mostra erro ou a API em vez do site | Imagem do Caddy sem o site | Ver o passo "Publicar no servidor" da última execução da `backend-cd` |
| `/fichas` dá 404 | Caddyfile sem o fallback para `index.html` | Confirmar `try_files {path} /index.html` em `deploy/azure/Caddyfile` |
| Site abre mas o login falha | API em baixo | Abrir `/saude` e ver os logs da API na VM |
