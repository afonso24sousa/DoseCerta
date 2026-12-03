# CÓPIAS DE SEGURANÇA E REPOSIÇÃO DO AMBIENTE DE DEMONSTRAÇÃO

| Campo | Valor |
|---|---|
| Grupo | G07 |
| Projeto | DoseCerta |
| Milestone de Entrega | m4 |
| Versão | v01 |
| Issue | I086 (Sprint 10) |
| Requisitos | RNF-045 Cópias de segurança; RNF-034 Tempo de reposição após falha grave |
| Ambiente | Ambiente de demonstração no Azure (`https://dosecerta.belgiumcentral.cloudapp.azure.com`), descrito em `m3-descricao-pipeline-ci-cd-v03.md` |

| Versão | Alterações |
|---|---|
| v01 | Primeira versão: cópia diária da base de dados e dos documentos com retenção de 7 dias, cópia antes de cada publicação, reposição de uma cópia, reposição da versão anterior da API, workflow de manutenção e exercício de recuperação. Correções do pedido de alterações da revisão (D1: com `--com-copia`, a versão anterior arranca diretamente sobre a cópia reposta; D2: ensaio de recuperação numa instância nova com 5 fichas) e ajuste ao site web publicado no mesmo `docker compose` (#162) |

## 1. Resumo

| Necessidade | Solução | Onde |
|---|---|---|
| Cópia diária da base de dados e dos documentos (RNF-045) | `copia-seguranca.sh diaria`, todos os dias às 03:30 UTC, no cron do utilizador da publicação | `deploy/azure/copia-seguranca.sh`; o cron é instalado pelo `publicar.sh` |
| Conservar as cópias dos últimos 7 dias (RNF-045) | Retenção automática no fim de cada cópia: 7 diárias e 3 de cada outro tipo | `copia-seguranca.sh` |
| Cópia antes de cada publicação | `copia-seguranca.sh antes-de-publicar`, chamada pelo `publicar.sh` antes de construir a versão nova | `deploy/azure/publicar.sh` |
| Repor uma cópia, também numa instância nova (RNF-034) | `repor-copia.sh <cópia \| ultima> --confirmar` | `deploy/azure/repor-copia.sh` |
| Repor a versão anterior da aplicação | `repor-versao-anterior.sh --confirmar [--com-copia <cópia>]` | `deploy/azure/repor-versao-anterior.sh` |
| Executar sem acesso SSH pessoal | Workflow `demonstracao-manutencao` (lançamento manual no GitHub) | `.github/workflows/demonstracao-manutencao.yml` |

Nenhum script guarda segredos: as palavras-passe vêm do `.env` da VM (escrito pelo `backend-cd` a partir dos GitHub Secrets) e chegam ao `sqlcmd` pelo ambiente do contentor, nunca pelos argumentos.

## 2. Conteúdo de uma cópia

Cada cópia fica numa pasta própria em `/srv/dosecerta/copias` (fora dos volumes do Docker), com o nome `<AAAAMMDDTHHMMSSZ>-<tipo>`:

| Ficheiro | Conteúdo |
|---|---|
| `dosecerta.bak.gz` | `BACKUP DATABASE [DoseCerta] ... WITH COPY_ONLY, CHECKSUM`, verificado com `RESTORE VERIFYONLY ... WITH CHECKSUM` antes de sair do contentor, e comprimido |
| `documentos.tar.gz` | Toda a pasta dos documentos da API (`/dados/documentos`, na VM `/srv/dosecerta/documentos`). A RNF-045 exige os dois: os documentos estão fora da base de dados e uma cópia só da base de dados deixaria referências a ficheiros inexistentes |
| `versao.txt` | Nome da cópia, momento UTC e imagem da API em funcionamento |
| `SHA256SUMS` | Somas de controlo dos três ficheiros, verificadas antes de qualquer reposição |

Decisões:

- A cópia da base de dados sai do contentor pelo `stdout` e os documentos são lidos num contentor temporário da imagem da API, como `root` e com o mesmo volume. Assim a cópia lê todos os ficheiros, seja qual for o dono que a API (utilizador `APP_UID` da imagem .NET) lhes deu, e os ficheiros da cópia ficam com o dono de quem a faz e permissões `600` (`umask 077`).
- A pasta só recebe o nome final depois de tudo escrito (`.<nome>.parcial` → `<nome>`): uma cópia interrompida nunca parece completa nem é apagada pela retenção em vez de uma boa.
- `COPY_ONLY` não interfere com outras cadeias de cópias; não se usa `COMPRESSION` porque a edição Express não a suporta (a compressão é feita com `gzip`).

Tipos de cópia e retenção:

| Tipo | Quando | Retidas |
|---|---|---|
| `diaria` | Cron, 03:30 UTC | 7 mais recentes (RNF-045: RPO ≤ 24 h) |
| `antes-de-publicar` | Cada publicação do `backend-cd` | 3 mais recentes |
| `antes-de-repor` | Antes de cada reposição | 3 mais recentes |
| `manual` | À mão ou pelo workflow | 3 mais recentes |

## 3. Procedimentos

Todos os comandos correm na VM, na pasta `/srv/dosecerta/app/deploy/azure`, ou pelo workflow `demonstracao-manutencao` (secção 4).

### 3.1 Fazer uma cópia agora

```bash
bash copia-seguranca.sh manual
ls -1 /srv/dosecerta/copias
```

### 3.2 Repor a versão anterior da API (publicação com erros)

O `publicar.sh` etiqueta a imagem em funcionamento como `dosecerta-demo-api:anterior` antes de construir a nova (o `docker image prune` não apaga imagens etiquetadas). Para voltar a ela, sem construir nada:

```bash
bash repor-versao-anterior.sh --confirmar
```

Passos: cópia `antes-de-repor`; a versão em funcionamento fica como `dosecerta-demo-api:revertida`; a anterior passa a `latest` e arranca (`docker compose up -d --no-build`). Se a versão nova tiver alterado o esquema da base de dados de forma incompatível, repor também a cópia `antes-de-publicar` dessa publicação:

```bash
bash repor-versao-anterior.sh --confirmar --com-copia <AAAAMMDDTHHMMSSZ>-antes-de-publicar
```

Com `--com-copia`, as etiquetas mudam **antes** da reposição: o `repor-copia.sh` faz a cópia `antes-de-repor`, para a API, repõe a base de dados e os documentos e, no fim, arranca já a versão anterior. A versão que se quer desfazer nunca arranca sobre a base de dados reposta, por isso nunca lhe aplica as suas migrações (`BaseDados__AplicarMigracoesNoArranque=true`). Se a reposição falhar a meio, o script indica como voltar à versão revertida.

A reposição dura até à publicação seguinte: para a tornar definitiva, reverter o Pull Request na `main` (o `backend-cd` publica a versão revertida).

### 3.3 Repor uma cópia

```bash
bash repor-copia.sh ultima --confirmar                # a cópia mais recente
bash repor-copia.sh 20261202T033000Z-diaria --confirmar
```

Passos: verificação das somas de controlo; SQL Server; cópia `antes-de-repor` do estado atual (se existir); paragem da API e do Caddy; `RESTORE DATABASE ... WITH REPLACE, CHECKSUM`; `init-db.sql`, que cria o login `dosecerta_app` se faltar e volta a ligar o utilizador da base de dados ao login (numa instância nova o SID é diferente); substituição dos documentos, com o dono da API; arranque da API e do Caddy (sem `--no-build`: as imagens existentes não são reconstruídas e, numa instância nova, é construída a imagem do Caddy com o site web).

### 3.4 Recuperação numa instância nova (RNF-034)

1. Criar a VM e o utilizador `dosecerta` como na secção 10 de `m3-descricao-pipeline-ci-cd-v03.md`.
2. Copiar a pasta da cópia para `/srv/dosecerta/copias/` (por exemplo com `scp` a partir de uma cópia descarregada, secção 6).
3. Publicar a aplicação: workflow `backend-cd` (`workflow_dispatch`), que envia `backend/`, `frontend-web/` e `deploy/azure/`, escreve o `.env` e cria a base de dados vazia.
4. Repor a cópia: `bash repor-copia.sh <cópia> --confirmar` (ou o workflow de manutenção com `repor-copia`).
5. Verificar `/saude`, o início de sessão e 5 fichas de teste; registar o tempo total.

Se a publicação do passo 3 falhar depois de enviar os ficheiros e o `.env`, o `repor-copia.sh` funciona na mesma sem base de dados nem imagem da API: arranca o SQL Server e constrói a imagem da API antes de repor os documentos, e a do Caddy no arranque final.

## 4. Workflow `demonstracao-manutencao`

Lançado à mão em **Actions → demonstracao-manutencao → Run workflow**, só sobre a `main`, com o environment `demonstracao` e a mesma chave SSH do `backend-cd`. Partilha o grupo de concorrência do `backend-cd`: nunca corre ao mesmo tempo que uma publicação.

| Ação | Executa na VM | Confirmação |
|---|---|---|
| `listar-copias` | Lista as cópias, o espaço ocupado e a linha do cron | — |
| `copia` | `copia-seguranca.sh manual` | — |
| `repor-versao-anterior` | `repor-versao-anterior.sh --confirmar` e espera pelo `/saude` | Escrever `CONFIRMAR` |
| `repor-copia` | `repor-copia.sh <cópia> --confirmar` e espera pelo `/saude` | Escrever `CONFIRMAR` |

O nome da cópia é validado (`ultima` ou `AAAAMMDDTHHMMSSZ-<tipo>`) antes de chegar à linha de comandos remota. O resumo da execução regista a ação, a cópia, a duração na VM e quem a lançou.

## 5. Verificação

### 5.1 Ensaio local (2026-12-02)

Feito com a pasta `deploy/azure` e `backend/` numa cópia isolada, com o Docker Desktop, palavras-passe fictícias só locais e os dados iniciais fictícios (I030) mais um documento de teste.

| Ensaio | Resultado | Duração |
|---|---|---|
| Primeira publicação (`publicar.sh`) | Sem cópia nem versão anterior («Primeira publicação nesta instância») | — |
| `copia-seguranca.sh manual` | `BACKUP` de 778 páginas, `RESTORE VERIFYONLY` válido, `SHA256SUMS` OK; o `documentos.tar.gz` contém o documento com o dono da API | 3 s |
| Estrago e `repor-copia.sh <cópia> --confirmar` | Cópia `antes-de-repor` criada; utilizador apagado e nome alterado voltam ao estado da cópia (4 utilizadores); documento apagado reposto com o dono `1654`; `/saude` 200; início de sessão responde (utilizador da base de dados ligado ao login) | 10 s |
| Segunda publicação com uma versão diferente | Cópia `antes-de-publicar`; a imagem anterior fica como `dosecerta-demo-api:anterior` | — |
| `repor-versao-anterior.sh --confirmar` | A API volta à imagem anterior; a versão nova fica como `revertida`; `/saude` 200; uma segunda execução não faz nada | 6 s |
| 9 cópias `diaria` seguidas | Ficam as 7 mais recentes; as cópias de outros tipos não são apagadas | — |
| Perda total (`docker compose down -v`, imagens da API e documentos apagados) e `repor-copia.sh ultima --confirmar` | Instância nova reposta: `/saude` 200, 4 utilizadores, 3 fichas fictícias, documento e início de sessão | 16 s (com a cache de construção do Docker; numa VM nova acresce a construção da imagem da API) |

Ensaio das correções (2026-12-02, 23:22 a 23:29 UTC), com a branch atualizada com a `main` (site web na imagem do Caddy, #162), os dados iniciais fictícios mais 2 fichas fictícias e um documento de teste (5 fichas, 4 utilizadores, 1 documento). Registos anexados às CORREÇÕES CONCLUÍDAS da Issue #163.

| Ensaio | Resultado | Duração |
|---|---|---|
| Primeira publicação (`publicar.sh`) e dados | API e Caddy (com o site) construídos e a funcionar; 5 fichas, 4 utilizadores e 1 documento | — |
| `copia-seguranca.sh manual` | `BACKUP` de 674 páginas, `RESTORE VERIFYONLY` válido, `SHA256SUMS` OK | — |
| **Recuperação numa instância nova (CA6, RNF-034):** perda total (`docker compose down -v`, imagens da API e do Caddy apagadas, pasta dos documentos vazia) e `repor-copia.sh ultima --confirmar` | Imagens da API e do Caddy construídas na reposição; `/saude` Saudavel; as **5 fichas** (Alberto Fictício Costa, Ana Fictícia, Joaquim Lopes Ensaio, Maria Fictícia Santos e Rosa Alves Ensaio), 4 utilizadores e o documento repostos; início de sessão da `ana@exemplo.pt`, as 4 fichas dela na OP-11 e o documento descarregado (OP-17, `200`) | 24 s (das 23:26:37 às 23:27:01, com a cache de construção do Docker) |
| Segunda publicação com uma versão diferente da API | Cópia `antes-de-publicar`; a v1 fica como `dosecerta-demo-api:anterior` e a v2 como `latest` | — |
| **`repor-versao-anterior.sh --confirmar --com-copia <antes-de-publicar>` (D1)** | Cópia `antes-de-repor`; etiquetas trocadas antes da reposição; amostras de 0,5 s dos contentores da API: o contentor da v2 que estava em funcionamento parou às 23:29:02 (passo 4/7) e o único contentor arrancado depois foi o da **v1**, às 23:29:09, sobre a base de dados reposta (a v2 não voltou a arrancar); a v2 fica como `revertida`; `/saude` Saudavel; 5 fichas, início de sessão e documento verificados | 19 s |

### 5.2 Exercício de recuperação no ambiente de demonstração (RNF-034)

A registar depois do merge (o `backend-cd` instala os scripts e o cron na VM):

| Passo | Resultado | Hora |
|---|---|---|
| Workflow `listar-copias`: linha do cron e cópia `antes-de-publicar` | | |
| Workflow `copia` | | |
| Workflow `repor-copia` com a cópia anterior | | |
| Verificação de 5 fichas de teste e do início de sessão | | |
| Tempo total (alvo: ≤ 2 h) | | |

## 6. Limitações

- As cópias ficam no disco da própria VM: protegem contra erros de publicação, de dados e da aplicação, mas não contra a perda da VM. Para o exercício da RNF-034 numa instância nova, a cópia tem de ser descarregada antes (`scp dosecerta@<domínio>:/srv/dosecerta/copias/<cópia> ...`). Uma cópia automática para fora da VM (por exemplo Azure Blob Storage) fica proposta para uma Issue própria, porque exige um recurso e um segredo novos.
- O cron depende do serviço `cron` da VM e do utilizador da publicação ter acesso ao Docker (já necessário para publicar). Sem `crontab`, o `publicar.sh` avisa e continua.
- A reposição da versão anterior só abrange a API. Desde o #162 (I040), o site web é construído na imagem do Caddy, no mesmo `docker compose`, mas essa imagem não é etiquetada como `anterior`: depois de `repor-versao-anterior.sh`, o site continua na versão mais recente. Como o site só fala com a API pela `/api/v1` documentada, isto só é um problema se a publicação desfeita tiver alterado o contrato da API; nesse caso, reverter o Pull Request na `main`. Etiquetar também a imagem do Caddy fica proposto para uma Issue própria.
