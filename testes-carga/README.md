# Testes de carga e de resiliência (I087)

Scripts do teste de carga da RNF-015 e dos testes de resiliência das notificações (RF-118, RF-119, RF-141, RNF-042,
RNF-043). Só dados fictícios (`@exemplo.pt`); nenhum segredo nos ficheiros nem nos resultados. Resultados e conclusões:
`docs/testes/m4-relatorio-testes-carga-resiliencia-v01.md` (e o PDF do relatório).

| Ficheiro | O quê |
|---|---|
| `carga-50-utilizadores.js` | k6: 50 utilizadores virtuais durante 1 hora (Backlog de Projeto m4 v03), a alternar de 10 em 10 s entre a lista diária (OP-50) e a confirmação de uma toma (OP-33); prepara os dados no `setup` (50 contas com palavras-passe ao acaso, 100 fichas, 180 tomas Leves por utilizador) e confirma no `teardown` as tomas que sobrarem. Limiares: p95 OP-50 < 2 s, p95 OP-33 < 1 s, 0% de 5xx. O resumo gravado não inclui os tokens do `setup` |
| `resiliencia-emails.py` | SMTP desligado: notificação na aplicação (RF-141), 3 reenvios de 5 em 5 minutos e «e-mail não entregue» (RF-118, RF-119); com `--so-ca2`, entrega no reenvio seguinte quando o SMTP volta (RF-118, CA2) |
| `resiliencia-smtp-mudo.py` | Tempo de espera esgotado do SMTP: um servidor que aceita a ligação e nunca responde |
| `resiliencia-reinicio.py` | Toma Grave cujo instante-limite dos Cuidadores passa com o backend parado: a notificação tem de ser criada até 5 minutos depois do reinício, uma só vez (RNF-042, RNF-043) |
| `comum.py` | Funções comuns dos testes de resiliência (pedidos à API, `docker compose`, consultas à base de dados e exportação para `resultados/`) |
| `docker-compose.resiliencia.yml` | Override do `deploy/azure/docker-compose.yml` para o ambiente local de ensaio: a API usa o SMTP de teste `smtp-teste`, que é o Mailpit (perfil `smtp`) ou o `smtp-mudo` (perfil `smtp-mudo`); sem nenhum dos dois ligado, o SMTP está desligado |
| `resultados/` | Resumos e saídas do k6 de cada execução; registos dos testes de resiliência, com a exportação das consultas à base de dados (`*-bd.txt`) e as linhas do registo da API sobre os envios (`*-api.log`) |

## Teste de carga (ambiente de demonstração)

k6 em contentor, sem instalação, a partir da pasta `testes-carga`:

```bash
docker run --rm -v "$PWD:/carga" -e URL_BASE=https://dosecerta.belgiumcentral.cloudapp.azure.com \
  -e HOJE=$(date -u +%F) -e RESUMO=/carga/resultados/k6-1h-resumo.json \
  grafana/k6:0.57.0 run --quiet /carga/carga-50-utilizadores.js
```

`UTILIZADORES`, `DURACAO` e `TOMAS_POR_MEDICACAO` mudam a carga (por exemplo `-e UTILIZADORES=2 -e DURACAO=45s` para
uma verificação rápida). O `HOJE` é a data de Lisboa (em dezembro coincide com a UTC). As tomas são marcadas a partir de
5 minutos depois do arranque e até às 23:59: com 1 hora de carga, arrancar até cerca das 22:40 ou depois da meia-noite.
Registar, com cada execução, o commit do backend publicado (execução do `backend-cd` na `main`).

## Testes de resiliência (ambiente local de ensaio)

Exigem desligar o SMTP e parar o backend, por isso correm num ambiente local igual ao de demonstração e não no
ambiente partilhado. Preparação, numa cópia do repositório com o commit a testar (por exemplo um `git worktree`):

```bash
cd deploy/azure
cp .env.example .env        # preencher com palavras-passe fictícias, só locais; DOMINIO=localhost
C="docker compose -f docker-compose.yml -f ../../testes-carga/docker-compose.resiliencia.yml"
$C up -d --build
# base de dados e utilizador da API, como no publicar.sh; depois as migrações (reinício da API) e os dados fictícios
$C exec -T -e DOSECERTA_APP_PASSWORD sqlserver sh -c \
  'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -I -i /dosecerta/init-db.sql'
$C restart api
bash aplicar-dados-ficticios.sh   # no Git Bash do Windows: MSYS_NO_PATHCONV=1 bash aplicar-dados-ficticios.sh
```

Execução (Python 3.9 ou mais recente, a partir da pasta `testes-carga`; cada script escreve em `resultados/`). Correm um
de cada vez, porque mudam o SMTP e a API do mesmo ambiente:

```bash
python resiliencia-emails.py https://localhost <pasta deploy/azure>             # cerca de 17 min
python resiliencia-emails.py https://localhost <pasta deploy/azure> --so-ca2    # cerca de 6 min
python resiliencia-smtp-mudo.py https://localhost <pasta deploy/azure>          # até cerca de 35 min
python resiliencia-reinicio.py https://localhost <pasta deploy/azure>           # cerca de 10 min
```

Os scripts ligam e desligam o Mailpit e o `smtp-mudo` e param e arrancam a API com o `docker compose`; as consultas à
base de dados correm com o `sqlcmd` dentro do contentor do SQL Server, com a palavra-passe do próprio contentor.
