# Testes de carga e de resiliência (I087)

Scripts do teste de carga da RNF-015 e dos testes de resiliência das notificações (RF-118, RF-119, RF-141, RNF-042).
Só dados fictícios (`@exemplo.pt`); nenhum segredo. Resultados e conclusões: `docs/testes/m4-relatorio-testes-carga-resiliencia-v01.md`.

| Ficheiro | O quê |
|---|---|
| `carga-50-utilizadores.js` | k6: 50 utilizadores virtuais durante 10 minutos, a alternar de 10 em 10 s entre a lista diária (OP-50) e a confirmação de uma toma (OP-33); prepara os dados no `setup` (50 contas, 100 fichas, 30 tomas por utilizador). Limiares: p95 OP-50 < 2 s, p95 OP-33 < 1 s, 0% de 5xx |
| `resiliencia-emails.py` | Notificação com o SMTP em baixo (RF-141), 3 reenvios de 5 em 5 minutos e «e-mail não entregue» (RF-118, RF-119), e entrega quando o SMTP volta antes do reenvio seguinte |
| `resiliencia-reinicio.py` | Toma Grave cujo instante-limite dos Cuidadores passa com o backend parado: a notificação tem de ser criada até 5 minutos depois do reinício, uma só vez (RNF-042, RNF-043) |
| `resultados/` | Resumo do k6 (`k6-resumo.json`, `k6-saida.txt`) e registos dos testes de resiliência |

## Execução

Teste de carga (k6 em contentor, sem instalação):

```bash
docker run --rm -v "$PWD:/carga" -e URL_BASE=https://dosecerta.belgiumcentral.cloudapp.azure.com \
  -e HOJE=$(date -u +%F) grafana/k6:0.57.0 run /carga/carga-50-utilizadores.js
```

`UTILIZADORES` e `DURACAO` mudam a carga (por exemplo `-e UTILIZADORES=2 -e DURACAO=40s` para uma verificação rápida).
O `HOJE` é a data de Lisboa (em dezembro coincide com a UTC).

Testes de resiliência: exigem controlar o SMTP e parar o backend, por isso correm num ambiente próprio, igual ao de
demonstração (`deploy/azure`, com Docker), e não no ambiente partilhado. Com um SMTP de teste (por exemplo o Mailpit)
num serviço `mailpit` desligado e a API configurada para ele (`Email__Servidor`, `Email__Porta`, `Email__UsarTls=false`):

```bash
python resiliencia-emails.py https://localhost "docker compose --profile smtp up -d mailpit"
python resiliencia-reinicio.py https://localhost "docker compose stop api" "docker compose start api"
```
