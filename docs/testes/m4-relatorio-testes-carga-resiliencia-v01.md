# RELATÓRIO DOS TESTES DE CARGA E DE RESILIÊNCIA

| Campo | Valor |
|---|---|
| Grupo | G07 |
| Projeto | DoseCerta |
| Milestone de Entrega | m4 |
| Versão | v01 |
| Issue | I087 (Sprint 10) |
| Requisitos | RNF-015 (com RNF-010 e RNF-011); RF-118, RF-119, RF-141; RNF-042, RNF-043 |
| Scripts | `testes-carga/` (`carga-50-utilizadores.js`, `resiliencia-emails.py`, `resiliencia-reinicio.py`) |
| Resultados | `testes-carga/resultados/` |

| Versão | Alterações |
|---|---|
| v01 | Teste de carga com 50 utilizadores no ambiente de demonstração e testes de resiliência do envio de e-mails e do reinício do backend |

## 1. Resumo

| Teste | Requisito | Alvo | Resultado | Conclusão |
|---|---|---|---|---|
| Carga, 50 utilizadores × 10 min | RNF-015, RNF-010 | Lista diária (OP-50): p95 ≤ 2 s | p95 = 85 ms (1500 pedidos) | Cumprido |
| Carga, 50 utilizadores × 10 min | RNF-015, RNF-011 | Confirmação (OP-33): p95 ≤ 1 s | p95 = 96 ms (1500 confirmações de tomas diferentes) | Cumprido |
| Carga, 50 utilizadores × 10 min | RNF-015 | 0% de respostas 5xx | 0% (3700 pedidos, todos com sucesso) | Cumprido |
| SMTP indisponível | RF-141 | A notificação existe na aplicação | A notificação aparece no histórico 5 s depois, com o e-mail «Pendente» | Cumprido |
| SMTP indisponível | RF-118, RF-119 | 3 reenvios de 5 em 5 min; depois «e-mail não entregue» | 1.ª tentativa às 12:42:33 e 3 reenvios até às 12:57:33; o histórico mostra `NaoEntregue` às 12:57:47 | Cumprido |
| SMTP volta antes do reenvio | RF-118 (CA2) | O e-mail é entregue no reenvio seguinte | 1.ª tentativa falhada às 13:09:33; SMTP ligado às 13:10:01; entregue no 1.º reenvio às 13:14:33 | Cumprido |
| Backend parado no instante-limite | RNF-042, RNF-043 | Notificação ≤ 5 min depois do reinício, uma só vez | Limite às 13:29:00 com o backend parado; backend de volta às 13:34:03; notificação criada às 13:34:02 (1.º ciclo), uma só | Cumprido |

## 2. Teste de carga (RNF-015)

### 2.1 Condições

| Item | Valor |
|---|---|
| Alvo | Ambiente de demonstração `https://dosecerta.belgiumcentral.cloudapp.azure.com` (CR1), versão da `main` em 2026-12-02 |
| Ferramenta | k6 0.57.0 (`grafana/k6:0.57.0` em contentor), a partir de um computador do grupo em Portugal |
| Momento | 2026-12-02, 12:41:39 a 12:51:56 UTC (hora de Lisboa) |
| Carga | 50 utilizadores virtuais em simultâneo durante 10 minutos (executor `constant-vus`) |
| Comportamento de cada utilizador | Consulta a lista diária do dia (OP-50), espera 10 s, confirma uma toma ainda pendente dessa lista (OP-33), espera 10 s |
| Dados (CR2, fictícios) | Criados no `setup`: 50 contas `carga-i087.<carimbo>.<n>@exemplo.pt`, cada uma Cuidador principal de 2 fichas (100 fichas); em cada ficha 5 medicações (1 Grave e 4 Leves) com 3 tomas no dia (30 itens na lista diária de cada utilizador e 30 tomas diferentes para as 30 confirmações) |
| Limiares do k6 | `http_req_duration{op:lista_diaria}` p95 < 2000 ms; `http_req_duration{op:confirmar_toma}` p95 < 1000 ms; `erros_servidor` (5xx) = 0 |

### 2.2 Resultados

| Operação | Pedidos | Média | Mediana | p90 | p95 | p99 | Máximo |
|---|---|---|---|---|---|---|---|
| OP-50 Lista diária | 1500 | 65 ms | 57 ms | 69 ms | **85 ms** | 293 ms | 362 ms |
| OP-33 Confirmar toma | 1500 | 72 ms | 68 ms | 84 ms | **96 ms** | 137 ms | 180 ms |

- 3700 pedidos HTTP no total (incluindo os 700 do `setup`), 6 pedidos por segundo; `http_req_failed` 0%.
- Verificações: 1500/1500 listas com `200` e 1500/1500 confirmações com `200`; nenhuma confirmação recusada e nenhum utilizador ficou sem toma por confirmar.
- Os três limiares passaram (k6 terminou com sucesso).

### 2.3 Desvios às condições de referência

- **CR2:** a CR2 prevê até 10 fichas por Utilizador com 90 dias de histórico; aqui cada Utilizador tem 2 fichas e só as tomas do dia (30 itens por lista, acima dos 20 itens por ficha da RNF-010 em total por pedido, abaixo do máximo de 200 itens com 10 fichas). As 100 fichas e os 50 Utilizadores coincidem com a CR2.
- **CR3:** a rede não foi limitada a 10/5 Mbit/s nem a 50 ms; foi usada a ligação real entre o computador do grupo e o Azure (Bélgica). Com tempos de 85 e 96 ms no p95, a margem para os alvos (2 s e 1 s) cobre largamente a latência acrescentada pela CR3.
- **Dados de carga no ambiente de demonstração:** as 50 contas e as 100 fichas `carga-i087.*` ficam na base de dados da demonstração (fictícias, identificáveis pelo prefixo).

## 3. Testes de resiliência das notificações

### 3.1 Condições

Os testes de resiliência exigem desligar o SMTP e parar o backend, por isso não correm no ambiente partilhado de demonstração: correm numa instância local igual à de demonstração (`deploy/azure/docker-compose.yml`: SQL Server 2022, API e Caddy, em Docker Desktop), com um servidor SMTP de teste (Mailpit) num serviço que começa desligado, e com o processo periódico como na demonstração (ciclo de 30 s).

### 3.2 Envio dos e-mails com o SMTP indisponível (RF-141, RF-118, RF-119)

Script `resiliencia-emails.py`. A Ana (Cuidadora principal) regista ocorrências numa ficha onde o Rui é Cuidador; cada ocorrência cria uma notificação `NovaOcorrencia` para o Rui, com e-mail (RF-115). Registo do script em `resultados/resiliencia-emails.log`; instantes das tentativas lidos da tabela `EnvioEmail`.

| Instante (UTC = Lisboa) | Acontecimento |
|---|---|
| 12:42:18 | N1 registada com o SMTP desligado |
| 12:42:23 | A notificação N1 já está no histórico do Rui (OP-51), com o e-mail `Pendente` (**RF-141**) |
| 12:42:33 | 1.ª tentativa de envio (ciclo seguinte do processo periódico): falha |
| 12:47:33, 12:52:33, 12:57:33 | 3 reenvios, de 5 em 5 minutos, todos falhados (`Reenvios` = 3) |
| 12:57:47 | O histórico do Rui mostra a N1 com o e-mail `NaoEntregue` (**RF-118, RF-119**) |
| 12:48:33 → 13:03:33 | A N2 (registada às 12:48) segue o mesmo caminho e também fica `NaoEntregue` |

Entrega quando o serviço volta antes do reenvio seguinte (RF-118, CA2), com `--so-ca2` (registo em `resultados/resiliencia-emails-ca2.log`):

| Instante | Acontecimento |
|---|---|
| 13:09:16 | Ocorrência registada com o SMTP desligado |
| 13:09:33 | 1.ª tentativa: falha (e-mail `Pendente`) |
| 13:10:01 | SMTP ligado |
| 13:14:33 | 1.º reenvio, 5 minutos depois da 1.ª tentativa: entregue (`Enviado`, `Reenvios` = 1); a mensagem «DoseCerta: tem uma nova notificação» chega à caixa de teste do Rui |

Notas:

- A 1.ª tentativa acontece no ciclo seguinte do processo periódico (até 30 s depois da notificação), e não no próprio pedido; está dentro do previsto no modelo de classes (passo 7 do processo periódico).
- O e-mail do convite (RF-136) seguiu as mesmas regras: no cenário CA2 foi entregue no 1.º reenvio, às 13:14:03.
- Uma primeira execução, às 12:38, foi interrompida por um erro do próprio script (procurava a notificação pelo texto da ocorrência); os registos dessa execução não entram nos resultados. Outra falha do script (o comando para ligar o SMTP no Windows) impediu o CA2 na execução completa, que foi repetido à parte com `--so-ca2`.

### 3.3 Recuperação de eventos depois de reiniciar o backend (RNF-042, RNF-043)

Script `resiliencia-reinicio.py` (registo em `resultados/resiliencia-reinicio.log`). Uma toma Grave por confirmar avisa os Cuidadores 30 minutos depois da hora prevista (RF-111, RF-112). O teste usa a conta fictícia `ana@exemplo.pt` e a ficha de Maria Fictícia Santos dos dados iniciais fictícios, porque o backend não gera tomas anteriores à criação da ficha (`Ficha.AtivaDesdeUtc`) e o teste precisa de uma toma com a hora prevista já passada.

| Instante (UTC = Lisboa) | Acontecimento |
|---|---|
| 13:26:24 | Tratamento Grave com uma toma prevista às 12:59 (pendente); instante-limite dos Cuidadores às 13:29:00 |
| 13:26:25 | Backend (API) parado: `docker compose stop api` |
| 13:29:00 | Instante-limite atingido com o backend parado |
| 13:34:03 | Backend de volta (`/saude` 200), 5 minutos depois do limite |
| 13:34:02 | Notificação `TomaEmAtraso` para a Cuidadora criada no primeiro ciclo do processo periódico, ainda durante o arranque (**RNF-042**: ≤ 5 min) |
| 13:35:40 | Na base de dados há uma só notificação desta toma (**RNF-043**: sem duplicados) e `CuidadoresNotificadosEmUtc` = 13:34:02 |

Uma primeira tentativa (13:15) usou uma ficha criada no próprio teste, com a hora prevista anterior à criação da ficha: a toma não foi gerada, como previsto pelas regras do backend, e o teste foi repetido com a ficha dos dados iniciais.

## 4. Conclusões e propostas

- **RNF-015, RNF-010 e RNF-011 cumpridos com margem** no ambiente de demonstração: com 50 utilizadores em simultâneo, o p95 da lista diária (85 ms) fica a 4% do alvo e o da confirmação (96 ms) a 10%, sem erros do servidor. A VM atual tem folga para a carga prevista.
- **RF-141, RF-118 e RF-119 cumpridos:** uma falha do SMTP nunca impede a notificação na aplicação; os reenvios seguem o intervalo de 5 minutos e o limite de 3; o e-mail fica identificado como não entregue no histórico e é entregue logo que o serviço volta.
- **RNF-042 e RNF-043 cumpridos:** as notificações cujo limite passou com o backend parado são criadas no primeiro ciclo depois do reinício, uma só vez.

Propostas (não são defeitos):

1. Repetir o teste de carga com a rede limitada da CR3 e com 10 fichas por utilizador (CR2) antes da avaliação final, para registar a margem nas condições exatas; o script já aceita outros volumes (`UTILIZADORES`, `DURACAO`).
2. Retirar da base de dados da demonstração as contas `carga-i087.*@exemplo.pt` e as respetivas fichas, se o grupo quiser a demonstração só com os dados iniciais (a reposição de uma cópia anterior ao teste, da I086, também o faz).
3. Os testes de resiliência correram numa instância local igual à de demonstração; no ambiente de demonstração só é possível repeti-los desligando o SMTP e parando a API, o que afeta quem o estiver a usar.
