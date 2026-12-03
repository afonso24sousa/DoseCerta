# RELATÓRIO DOS TESTES DE CARGA E DE RESILIÊNCIA

| Campo | Valor |
|---|---|
| Grupo | G07 |
| Projeto | DoseCerta |
| Milestone de Entrega | m4 |
| Versão | v01 |
| Issue | I087 (Sprint 10) |
| Requisitos | RNF-015 (com RNF-010 e RNF-011); RF-118, RF-119, RF-141; RNF-042, RNF-043 |
| Critérios (Backlog de Projeto m4 v03) | Teste de carga com 50 utilizadores virtuais em simultâneo durante 1 hora no ambiente de demonstração; testes de resiliência que simulam a falha e o tempo de espera esgotado do servidor SMTP; relatório com os resultados medidos, o commit e a data de cada execução |
| Scripts | `testes-carga/` (`carga-50-utilizadores.js`, `resiliencia-emails.py`, `resiliencia-smtp-mudo.py`, `resiliencia-reinicio.py`, `comum.py`, `docker-compose.resiliencia.yml`) |
| Resultados | `testes-carga/resultados/` |

| Versão | Alterações |
|---|---|
| v01 | Teste de carga com 50 utilizadores no ambiente de demonstração (10 minutos e 1 hora) e testes de resiliência do envio de e-mails (SMTP desligado e SMTP sem resposta) e do reinício do backend; versão entregue com as correções dos dois pedidos de alterações da revisão (D1 a D8) |

## 1. Resumo

| Teste | Requisito | Alvo | Resultado | Conclusão |
|---|---|---|---|---|
| Carga, 50 utilizadores × 1 hora (execução C2) | RNF-015, RNF-010 | Lista diária (OP-50): p95 ≤ 2 s | p95 = 183 ms (8900 pedidos) | Cumprido nas condições do teste (desvios em 2.4) |
| Carga, 50 utilizadores × 1 hora (C2) | RNF-015, RNF-011 | Confirmação (OP-33): p95 ≤ 1 s | p95 = 78 ms (8900 confirmações de tomas diferentes) | Cumprido nas condições do teste (desvios em 2.4) |
| Carga, 50 utilizadores × 1 hora (C2) | RNF-015 | 0% de respostas 5xx | 0% (18 650 pedidos) | Cumprido |
| SMTP desligado (R1) | RF-141 | A notificação existe na aplicação | No histórico 5 s depois, com o e-mail «Pendente» | Cumprido |
| SMTP desligado (R1) | RF-118, RF-119 | 3 reenvios de 5 em 5 min; depois «não entregue» | Tentativas às 22:23:03, 22:28:03, 22:33:03 e 22:38:03; `NaoEntregue` com 3 reenvios | Cumprido |
| SMTP de volta antes do reenvio (R1 e R2) | RF-118 (CA2) | Entregue no reenvio seguinte | R1: N2 entregue às 22:39:03; R2: 1.ª tentativa falhada às 22:39:33 e entrega às 22:44:33 | Cumprido |
| SMTP sem resposta, tempo de espera esgotado (R3) | RF-118, RF-119, RF-141 | Cada tentativa termina por tempo esgotado e conta como falhada; no fim «não entregue» | A notificação fica registada (RF-141), mas a 1.ª tentativa **não terminou em 10 minutos** e bloqueou o processo periódico; depois de o servidor fechar a ligação, 3 reenvios e `NaoEntregue` | **Não cumprido: defeito do backend (secção 3.4)** |
| Backend parado no instante-limite (R4) | RNF-042, RNF-043 | Notificação ≤ 5 min depois do reinício, uma só vez | Limite às 23:14:00 com o backend parado; backend de volta às 23:19:05; notificação criada às 23:19:04, uma só | Cumprido |

## 2. Teste de carga (RNF-015)

### 2.1 Execuções

| Execução | Data e hora (UTC = Lisboa) | Ambiente | Commit do backend | Duração | Registos |
|---|---|---|---|---|---|
| C1 | 2026-12-02, 12:41:39 a 12:51:56 | Demonstração, `https://dosecerta.belgiumcentral.cloudapp.azure.com` | 94662a1 (`backend-cd` de 2026-12-02 00:39) | 10 min (método da RNF-015) | `k6-10min-inicio.txt`, `k6-10min-saida.txt`, `k6-10min-resumo.json` |
| C2 | 2026-12-02, 22:19:06 a 23:19:34 | Demonstração, o mesmo endereço | 247ddca (`backend-cd` n.º 18, de 2026-12-02 21:14) | 1 hora (critério do Backlog de Projeto m4 v03) | `k6-1h-execucao.txt`, `k6-1h-saida.txt`, `k6-1h-resumo.json` |

A C2 é a execução que cumpre o critério aprovado; a C1 fica como referência, com o método de 10 minutos da RNF-015.

### 2.2 Condições

| Item | Valor |
|---|---|
| Ferramenta | k6 0.57.0 (`grafana/k6:0.57.0` em contentor), a partir de um computador do grupo em Portugal |
| Carga | 50 utilizadores virtuais em simultâneo (executor `constant-vus`) |
| Comportamento de cada utilizador | Consulta a lista diária do dia (OP-50), espera 10 s, confirma uma toma ainda pendente dessa lista (OP-33), espera 10 s |
| Dados (CR2, fictícios) | Criados no `setup`: 50 contas `carga-i087.<carimbo>.<n>@exemplo.pt` com palavras-passe ao acaso, cada uma Cuidador principal de 2 fichas (100 fichas), com 5 medicações por ficha. C1: 3 tomas por medicação (30 itens por lista, 1 Grave e 4 Leves por ficha). C2: 18 tomas Leves por medicação (180 itens por lista), uma por cada confirmação de 1 hora; no `teardown`, as 100 tomas que sobraram foram confirmadas, para não gerarem notificações de atraso na demonstração |
| Limiares do k6 | `http_req_duration{op:lista_diaria}` p95 < 2000 ms; `http_req_duration{op:confirmar_toma}` p95 < 1000 ms; `erros_servidor` (5xx) = 0 |
| Segredos | O resumo do k6 não inclui os tokens do `setup` (o `handleSummary` retira o `setup_data`) |
| Execução em simultâneo | A C2 (22:19 a 23:19) correu ao mesmo tempo que os testes de resiliência R1 a R4 (secção 3, 22:22 a 23:20), no mesmo computador do grupo: o k6 e o ambiente local de ensaio partilharam o processador e a ligação, o que pode ter acrescentado tempo às medições do k6 (o servidor medido, a VM de demonstração, não foi afetado). Os tempos da C2 são, por isso, um limite superior; com p95 abaixo de 10% dos alvos, as conclusões não mudam |

### 2.3 Resultados

| Execução | Operação | Pedidos | Média | Mediana | p90 | p95 | p99 | Máximo |
|---|---|---|---|---|---|---|---|---|
| C2 (1 hora) | OP-50 Lista diária (180 itens) | 8900 | 169 ms | 160 ms | 174 ms | **183 ms** | 538 ms | 970 ms |
| C2 (1 hora) | OP-33 Confirmar toma | 8900 | 66 ms | 64 ms | 73 ms | **78 ms** | 113 ms | 695 ms |
| C1 (10 min) | OP-50 Lista diária (30 itens) | 1500 | 65 ms | 57 ms | 69 ms | **85 ms** | 293 ms | 362 ms |
| C1 (10 min) | OP-33 Confirmar toma | 1500 | 72 ms | 68 ms | 84 ms | **96 ms** | 137 ms | 180 ms |

- C2: 18 650 pedidos HTTP (700 do `setup`, 17 800 da carga e 150 do `teardown`), `http_req_failed` 0%; verificações 8900/8900 listas com `200` e 8900/8900 confirmações com `200`; nenhuma confirmação recusada e nenhum utilizador sem toma por confirmar. Os três limiares passaram (k6 terminou com sucesso).
- C1: 3700 pedidos (700 do `setup`), as mesmas verificações sem falhas (1500/1500 e 1500/1500).
- O p95 da lista diária subiu de 85 ms para 183 ms entre a C1 e a C2 porque cada lista passou de 30 para 180 itens; mesmo assim corresponde a 9% do alvo de 2 s. O p95 da confirmação corresponde a 8% do alvo de 1 s.

### 2.4 Desvios às condições de referência

Os resultados valem nas condições do teste, com estes desvios às condições de referência da RNF-010 e da RNF-011:

- **CR2:** a CR2 prevê até 10 fichas por Utilizador com 90 dias de histórico e compromissos; aqui cada Utilizador tem 2 fichas, só com as tomas do dia e sem compromissos. A RNF-010 refere até 10 fichas com até 20 itens cada (200 itens); a C2 usa 180 itens por lista (90 por ficha), perto desse total, mas em 2 fichas. As 100 fichas e os 50 Utilizadores coincidem com a CR2.
- **CR3:** a rede não foi limitada a 10/5 Mbit/s nem a 50 ms; foi usada a ligação real entre o computador do grupo e o Azure (Bélgica). Uma latência acrescentada de 50 ms por pedido manteria os p95 muito abaixo dos alvos, mas isso não foi medido.
- **Dados de carga no ambiente de demonstração:** as contas e as fichas `carga-i087.*` (100 contas e 200 fichas, das duas execuções) ficam na base de dados da demonstração; são fictícias, identificáveis pelo prefixo e com palavras-passe ao acaso na C2.

## 3. Testes de resiliência das notificações

### 3.1 Condições e execuções

Os testes de resiliência exigem desligar o SMTP e parar o backend, por isso não correm no ambiente partilhado de demonstração: correm num ambiente local igual ao de demonstração (`deploy/azure/docker-compose.yml`: SQL Server 2022, API e Caddy, em Docker Desktop), com o override `testes-carga/docker-compose.resiliencia.yml`, que aponta a API para um SMTP de teste: o Mailpit (perfil `smtp`) ou o `smtp-mudo` (perfil `smtp-mudo`), ambos desligados no início. O processo periódico corre como na demonstração (ciclo de 30 s). A base de dados foi criada de novo antes dos testes, com os dados iniciais fictícios.

| Execução | Data e hora (UTC = Lisboa) | Commit do backend | Script | Registos |
|---|---|---|---|---|
| R1 | 2026-12-02, 22:22:57 a 22:39:18 | 247ddca (`main`) | `resiliencia-emails.py` | `resiliencia-emails.log`, `-bd.txt`, `-api.log` |
| R2 | 2026-12-02, 22:39:28 a 22:44:38 | 247ddca | `resiliencia-emails.py --so-ca2` | `resiliencia-emails-ca2.log`, `-bd.txt`, `-api.log` |
| R3 | 2026-12-02, 22:44:51 a 23:10:47 | 247ddca | `resiliencia-smtp-mudo.py` | `resiliencia-smtp-mudo.log`, `-bd.txt`, `-api.log` |
| R4 | 2026-12-02, 23:11:09 a 23:20:06 | 247ddca | `resiliencia-reinicio.py` | `resiliencia-reinicio.log`, `-bd.txt` |

Os registos `*.log` são escritos pelos scripts. Os instantes das tentativas vêm da tabela `EnvioEmail`, consultada de 15 em 15 s; os ficheiros `*-bd.txt` têm as consultas e o resultado final, e os `*-api.log` as linhas do registo da API sobre os envios. Nenhuma linha dos registos foi escrita à mão.

### 3.2 SMTP desligado (R1: RF-141, RF-118, RF-119)

A Ana (Cuidadora principal) regista ocorrências numa ficha onde o Rui é Cuidador; cada ocorrência cria uma notificação `NovaOcorrencia` para o Rui, com e-mail (RF-115).

| Instante | Acontecimento |
|---|---|
| 22:23:00 | N1 registada com o SMTP desligado |
| 22:23:03 | 1.ª tentativa (ciclo do processo periódico): falha |
| 22:23:05 | N1 no histórico do Rui (OP-51), com o e-mail `Pendente` (**RF-141**) |
| 22:28:03, 22:33:03, 22:38:03 | 3 reenvios, de 5 em 5 minutos, todos falhados |
| 22:38:15 | N1 `NaoEntregue` com 3 reenvios, também no histórico do Rui (**RF-118, RF-119**); o script liga o Mailpit |
| 22:29:03 a 22:34:03 | N2 (registada às 22:29:01) falha a 1.ª tentativa e o 1.º reenvio |
| 22:39:03 | 2.º reenvio de N2, com o SMTP de volta: `Enviado` (**RF-118, CA2**); a mensagem «DoseCerta: tem uma nova notificação» chega à caixa de teste do Rui |

### 3.3 SMTP de volta antes do reenvio seguinte (R2: RF-118, CA2)

| Instante | Acontecimento |
|---|---|
| 22:39:28 | Ocorrência registada com o SMTP desligado |
| 22:39:33 | 1.ª tentativa: falha (e-mail `Pendente`) |
| 22:39:45 | SMTP de teste ligado |
| 22:44:33 | 1.º reenvio, 5 minutos depois: `Enviado` com 1 reenvio; a mensagem e a do convite (RF-136) chegam à caixa de teste do Rui |

### 3.4 SMTP sem resposta: tempo de espera esgotado (R3)

O `smtp-mudo` aceita a ligação TCP e nunca responde, como um servidor que deixa de responder a meio.

| Instante | Acontecimento |
|---|---|
| 22:44:52 | N1 registada; no histórico do Rui 5 s depois, com o e-mail `Pendente` (**RF-141 cumprido**) |
| 22:45:03 | O ciclo do processo periódico começa os envios (primeiro o e-mail do convite) e fica à espera do servidor |
| 22:47:00 | N2 registada |
| 22:54:57 | Passados 10 minutos, nenhuma tentativa terminou: a N1 continua sem tentativa registada e a N2 nunca foi tentada |
| 22:55:01 | O `smtp-mudo` é desligado e a ligação fecha: o envio pendente falha e o processo periódico retoma |
| 22:55:05 a 23:10:33 | N1 e N2 seguem os reenvios de 5 em 5 minutos e terminam `NaoEntregue` com 3 reenvios (23:05:33 e 23:10:33) |

**Defeito encontrado (fora do âmbito desta tarefa):** o `EmailSenderSmtp` envia com `SmtpClient.SendMailAsync` sem tempo limite (o `SmtpClient.Timeout` não se aplica aos envios assíncronos e o token só é cancelado quando a aplicação para). Com um servidor que não responde, a tentativa nunca termina. Como o `ProcessoPeriodico` executa os passos em sequência, todo o ciclo fica parado enquanto isso acontece: além dos e-mails, deixam de ser criadas as notificações de tomas em atraso (RF-111 a RF-113), os avisos de compromissos e a conclusão das tomas não confirmadas. A correção altera o `backend/`, por isso fica proposta ao grupo numa Issue própria (tempo de espera configurável no envio, tratado como falha da tentativa, e teste com um servidor que não responde). Depois da correção, este script verifica-a sem alterações.

### 3.5 Recuperação de eventos depois de reiniciar o backend (R4: RNF-042, RNF-043)

Uma toma Grave por confirmar avisa os Cuidadores 30 minutos depois da hora prevista (RF-111, RF-112). O teste usa a conta fictícia `ana@exemplo.pt` e a ficha de Maria Fictícia Santos dos dados iniciais fictícios, porque o backend não gera tomas anteriores à criação da ficha (`Ficha.AtivaDesdeUtc`) e o teste precisa de uma toma com a hora prevista já passada.

| Instante | Acontecimento |
|---|---|
| 23:11:09 | Tratamento Grave com uma toma prevista às 22:44 (pendente); instante-limite dos Cuidadores às 23:14:00 |
| 23:11:10 | Backend (API) parado: `docker compose stop api` |
| 23:14:00 | Instante-limite atingido com o backend parado |
| 23:19:05 | Backend de volta (`docker compose start api`, `/saude` 200), 5 minutos depois do limite |
| 23:19:04 | Notificação `TomaEmAtraso` criada no primeiro ciclo do processo periódico, durante o arranque (**RNF-042**: ≤ 5 min) |
| 1 min depois | Consulta à base de dados (`resiliencia-reinicio-bd.txt`): uma só notificação `TomaEmAtraso` desta toma para a Ana (**RNF-043**: sem duplicados) |

## 4. Conclusões e propostas

- **RNF-015, RNF-010 e RNF-011 cumpridos nas condições do teste** (desvios à CR2 e à CR3 na secção 2.4), no ambiente de demonstração e com 1 hora de carga: com 50 utilizadores em simultâneo, o p95 da lista diária (183 ms, com 180 itens) corresponde a 9% do alvo e o da confirmação (78 ms) a 8%, sem erros do servidor. A VM atual tem folga para a carga prevista.
- **RF-141, RF-118 e RF-119 cumpridos com o SMTP indisponível** (ligação recusada): uma falha do SMTP nunca impede a notificação na aplicação; os reenvios seguem o intervalo de 5 minutos e o limite de 3; o e-mail fica identificado como não entregue no histórico e é entregue logo que o serviço volta.
- **Tempo de espera esgotado do SMTP: não cumprido.** A notificação na aplicação mantém-se (RF-141), mas o envio fica bloqueado enquanto o servidor não responde e para todo o processo periódico (secção 3.4). É um defeito do backend, para corrigir numa Issue própria.
- **RNF-042 e RNF-043 cumpridos:** as notificações cujo limite passou com o backend parado são criadas no primeiro ciclo depois do reinício, uma só vez.

Propostas:

1. Issue para o tempo de espera do envio de e-mails (secção 3.4), com prioridade, porque afeta as notificações de segurança das tomas Graves.
2. Repetir o teste de carga com a rede limitada da CR3 e com 10 fichas por utilizador (CR2) antes da avaliação final, para registar a margem nas condições exatas; o script já aceita outros volumes (`UTILIZADORES`, `DURACAO`, `TOMAS_POR_MEDICACAO`).
3. Retirar da base de dados da demonstração as contas `carga-i087.*@exemplo.pt` e as respetivas fichas antes da avaliação da m4 (por exemplo com a reposição de uma cópia anterior ao teste, da I086).
4. Os testes de resiliência correram num ambiente local igual ao de demonstração; no ambiente de demonstração só é possível repeti-los desligando o SMTP e parando a API, o que afeta quem o estiver a usar.
