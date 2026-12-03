"""DoseCerta (G07) - Teste de resiliência com o tempo de espera esgotado do servidor SMTP (Issue I087; RF-118, RF-119,
RF-141; critério do Backlog de Projeto m4 v03: «simulam a falha e o tempo de espera esgotado do servidor SMTP»).

Corre contra o ambiente local de ensaio (deploy/azure com o override docker-compose.resiliencia.yml). O SMTP de teste é o
serviço smtp-mudo: aceita a ligação TCP e nunca responde, como um servidor que deixou de responder a meio.
Esperado: a notificação continua registada (RF-141); a tentativa de envio termina por tempo de espera esgotado e conta
como falhada; há reenvios de 5 em 5 minutos e, no fim, «não entregue» (RF-118, RF-119); e o processo periódico continua
a tratar os outros trabalhos (por exemplo, a segunda ocorrência N2).

Passos:
  1. smtp-mudo ligado; a Ana regista N1 na ficha onde o Rui é Cuidador.
  2. Aos 2 minutos, N2. O script segue o e-mail de N1 e de N2 na tabela EnvioEmail, de 15 em 15 s.
  3. Se ao fim de OBSERVAR_MIN minutos (por omissão 10) a 1.ª tentativa de N1 continuar sem terminar, o envio ficou
     bloqueado: o script regista-o, desliga o smtp-mudo (a ligação fecha) e segue a recuperação até N1 e N2 terminarem.

Uso: python resiliencia-smtp-mudo.py <url base> <pasta deploy/azure> [OBSERVAR_MIN]
"""
import os
import sys
import time
from datetime import datetime, timezone

from comum import CONSULTA_ENVIOS, PASTA_TESTES, Ensaio

NOME = 'resiliencia-smtp-mudo'
OBSERVAR_MIN = int(sys.argv[3]) if len(sys.argv) > 3 else 10
RESULTADOS = os.path.join(PASTA_TESTES, 'resultados')
BD = os.path.join(RESULTADOS, f'{NOME}-bd.txt')
API = os.path.join(RESULTADOS, f'{NOME}-api.log')
ensaio = Ensaio(sys.argv[1], sys.argv[2], os.path.join(RESULTADOS, f'{NOME}.log'))
open(BD, 'w', encoding='utf-8').close()
inicio = datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')

ensaio.compose('--profile', 'smtp', 'stop', 'mailpit')
ensaio.compose('--profile', 'smtp-mudo', 'up', '-d', 'smtp-mudo')
ensaio.log(f'Início contra {ensaio.base}; SMTP de teste = smtp-mudo (aceita a ligação e não responde)')
ficha, ana, email_rui, rui = ensaio.ficha_com_cuidador(NOME)
ensaio.log(f'Contas fictícias, ficha e associação do Rui ({email_rui}) como Cuidador criadas')

anteriores = {}


def seguir():
    envios = ensaio.envios_de_ocorrencias(email_rui)
    for i, e in enumerate(envios):
        chave = (e['estado'], e['reenvios'], e['ultima'])
        if anteriores.get(i) != chave:
            ensaio.log(f"N{i + 1}: e-mail {e['estado']}, reenvios {e['reenvios']}, 1.ª tentativa {e['primeira']}, "
                       f"última tentativa {e['ultima']}, próxima {e['proxima']} (t0 + {int(time.time() - t0)} s)")
            anteriores[i] = chave
    return envios


def no_historico():
    estado, lista = ensaio.pedido('GET', '/notificacoes', token=rui)
    assert estado == 200, (estado, lista)
    return [(n.get('tipo'), n.get('email')) for n in lista if n.get('tipo') == 'NovaOcorrencia']


ensaio.ocorrencia(ana, ficha, 'Queda ligeira sem lesões (N1).')
t0 = time.time()
ensaio.log('N1 registada pela Ana')
time.sleep(5)
ensaio.log(f'RF-141: notificações NovaOcorrencia no histórico do Rui (OP-51) = {no_historico()}')

n2_criada = bloqueado = False
while time.time() - t0 < OBSERVAR_MIN * 60:
    if not n2_criada and time.time() - t0 >= 2 * 60:
        ensaio.ocorrencia(ana, ficha, 'Recusou o almoço (N2).')
        n2_criada = True
        ensaio.log('N2 registada pela Ana')
    envios = seguir()
    if len(envios) > 1 and all(e['estado'] != 'Pendente' for e in envios):
        break
    time.sleep(15)
else:
    envios = seguir()
    bloqueado = bool(envios) and envios[0]['ultima'] == 'NULL'

if bloqueado:
    ensaio.log(f'Ao fim de {OBSERVAR_MIN} min, a 1.ª tentativa de N1 continua sem terminar e N2 não foi tentada: '
               'o envio está bloqueado à espera do servidor SMTP (sem tempo de espera)')
    ensaio.exportar_sql(BD, f'E-mails das ocorrências para {email_rui} com o smtp-mudo ligado há {OBSERVAR_MIN} min',
                        CONSULTA_ENVIOS.format(email=email_rui))
    ensaio.exportar_sql(BD, 'Outros e-mails pendentes e devidos (também à espera do mesmo ciclo do processo periódico)',
                        "SELECT COUNT(*) AS PendentesDevidos FROM dbo.EnvioEmail "
                        "WHERE Estado = 'Pendente' AND (ProximaTentativaEmUtc IS NULL OR ProximaTentativaEmUtc <= SYSUTCDATETIME());")
    ensaio.compose('--profile', 'smtp-mudo', 'stop', 'smtp-mudo')
    desligado = time.time()
    ensaio.log('smtp-mudo desligado (a ligação fecha); a seguir a recuperação')
    while time.time() - desligado < 25 * 60:
        envios = seguir()
        if len(envios) > 1 and all(e['estado'] != 'Pendente' for e in envios):
            break
        time.sleep(15)

envios = seguir()
ensaio.log(f'Histórico do Rui (OP-51): {no_historico()}')
ensaio.exportar_sql(BD, f'E-mails das ocorrências para {email_rui} no fim do teste', CONSULTA_ENVIOS.format(email=email_rui))
ensaio.compose('--profile', 'smtp-mudo', 'stop', 'smtp-mudo')
linhas = ensaio.exportar_registo_api(API, inicio)
ensaio.log(f'Exportados: {os.path.basename(BD)} (consultas e resultados) e {os.path.basename(API)} ({linhas} linhas)')
estados = ', '.join(f"N{i + 1} = {e['estado']} com {e['reenvios']} reenvios" for i, e in enumerate(envios))
ensaio.log(f'Resultado: {"BLOQUEADO enquanto o servidor não respondeu; depois: " if bloqueado else ""}{estados} '
           '(esperado: cada tentativa termina por tempo de espera esgotado e, no fim, NaoEntregue com 3 reenvios)')
