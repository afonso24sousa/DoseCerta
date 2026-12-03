"""DoseCerta (G07) - Teste de resiliência do envio dos e-mails de notificação (Issue I087; RF-118, RF-119, RF-141).

Corre contra o ambiente local de ensaio (deploy/azure com o override docker-compose.resiliencia.yml), com o SMTP de
teste desligado no início. O script liga o Mailpit quando o cenário o pede, segue cada tentativa de envio na tabela
EnvioEmail (de 15 em 15 s) e grava, em resultados/, o registo, a exportação das consultas à base de dados (com as
consultas) e as linhas do registo da API sobre os envios. Só dados fictícios (@exemplo.pt).

Cenário completo (processo periódico de 30 em 30 s):
  t0       A Ana regista a ocorrência N1 na ficha onde o Rui é Cuidador: a notificação existe na aplicação mesmo com o
           SMTP em baixo (RF-141); o e-mail fica Pendente e a 1.ª tentativa falha.
  t0+6min  Ocorrência N2, também com o SMTP em baixo.
  ~t0+15   N1 esgota os 3 reenvios (de 5 em 5 min) e fica NaoEntregue (RF-118, RF-119); o script liga o Mailpit.
  ~t0+16   O reenvio seguinte de N2 é entregue (RF-118, CA2: serviço disponível antes da tentativa seguinte).

Uso: python resiliencia-emails.py <url base> <pasta deploy/azure> [--so-ca2]
  --so-ca2  só a segunda parte (RF-118, CA2): uma ocorrência com o SMTP em baixo, o SMTP ligado depois da 1.ª
            tentativa falhada e a entrega no reenvio seguinte (cerca de 6 minutos).
"""
import json
import os
import sys
import time
import urllib.request
from datetime import datetime, timezone

from comum import CONSULTA_ENVIOS, PASTA_TESTES, Ensaio

SO_CA2 = '--so-ca2' in sys.argv
NOME = 'resiliencia-emails-ca2' if SO_CA2 else 'resiliencia-emails'
RESULTADOS = os.path.join(PASTA_TESTES, 'resultados')
BD = os.path.join(RESULTADOS, f'{NOME}-bd.txt')
API = os.path.join(RESULTADOS, f'{NOME}-api.log')
ensaio = Ensaio(sys.argv[1], sys.argv[2], os.path.join(RESULTADOS, f'{NOME}.log'))
open(BD, 'w', encoding='utf-8').close()
inicio = datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')

ensaio.compose('--profile', 'smtp', 'stop', 'mailpit')
ensaio.log(f'Início ({"só CA2" if SO_CA2 else "cenário completo"}) contra {ensaio.base}; SMTP de teste desligado')
ficha, ana, email_rui, rui = ensaio.ficha_com_cuidador(NOME)
ensaio.log(f'Contas fictícias, ficha e associação do Rui ({email_rui}) como Cuidador criadas')


def nome(i):
    return f'N{i + 1}'


anteriores = {}


def seguir():
    """Regista cada mudança do e-mail das ocorrências (estado, reenvios, última tentativa) e devolve a lista."""
    envios = ensaio.envios_de_ocorrencias(email_rui)
    for i, e in enumerate(envios):
        chave = (e['estado'], e['reenvios'], e['ultima'])
        if anteriores.get(i) != chave:
            ensaio.log(f"{nome(i)}: e-mail {e['estado']}, reenvios {e['reenvios']}, 1.ª tentativa {e['primeira']}, "
                       f"última tentativa {e['ultima']}, próxima {e['proxima']} (t0 + {int(time.time() - t0)} s)")
            anteriores[i] = chave
    return envios


def no_historico(indice):
    """Estado do e-mail da notificação NovaOcorrencia no histórico do Rui (OP-51), pela ordem de criação."""
    estado, lista = ensaio.pedido('GET', '/notificacoes', token=rui)
    assert estado == 200, (estado, lista)
    ocorrencias = sorted((n for n in lista if n.get('tipo') == 'NovaOcorrencia'), key=lambda n: n.get('criadaEm') or '')
    return ocorrencias[indice].get('email') if len(ocorrencias) > indice else None


ensaio.ocorrencia(ana, ficha, 'Queda ligeira sem lesões (N1).')
t0 = time.time()
ensaio.log('N1 registada pela Ana (SMTP desligado)')
time.sleep(5)
ensaio.log(f'RF-141: N1 no histórico do Rui (OP-51) com o e-mail = {no_historico(0)}')

if SO_CA2:
    while True:  # espera pela 1.ª tentativa (falhada)
        envios = seguir()
        if envios and envios[0]['ultima'] != 'NULL':
            break
        time.sleep(5)
    ensaio.compose('--profile', 'smtp', 'up', '-d', 'mailpit')
    ensaio.log('SMTP de teste ligado depois da 1.ª tentativa falhada e antes do 1.º reenvio')
    while time.time() - t0 < 12 * 60:
        if seguir()[0]['estado'] != 'Pendente':
            break
        time.sleep(15)
    ensaio.log(f'Histórico do Rui (OP-51): N1 com o e-mail = {no_historico(0)}')
    resultado = f"N1 = {seguir()[0]['estado']} (esperado Enviado no reenvio seguinte)"
else:
    n2_criada = smtp_ligado = False
    while time.time() - t0 < 40 * 60:
        if not n2_criada and time.time() - t0 >= 6 * 60:
            ensaio.ocorrencia(ana, ficha, 'Recusou o almoço (N2).')
            n2_criada = True
            ensaio.log('N2 registada pela Ana (SMTP ainda desligado)')
        envios = seguir()
        if not smtp_ligado and envios and envios[0]['estado'] == 'NaoEntregue':
            ensaio.log(f'Histórico do Rui (OP-51): N1 com o e-mail = {no_historico(0)}')
            ensaio.compose('--profile', 'smtp', 'up', '-d', 'mailpit')
            smtp_ligado = True
            ensaio.log('SMTP de teste ligado (depois de N1 ficar NaoEntregue, antes do reenvio seguinte de N2)')
        if len(envios) > 1 and envios[1]['estado'] != 'Pendente':
            break
        time.sleep(15)
    envios = seguir()
    ensaio.log(f'Histórico do Rui (OP-51): N1 = {no_historico(0)}; N2 = {no_historico(1)}')
    resultado = (f"N1 = {envios[0]['estado']} com {envios[0]['reenvios']} reenvios (esperado NaoEntregue com 3); "
                 f"N2 = {envios[1]['estado'] if len(envios) > 1 else None} (esperado Enviado)")

ensaio.exportar_sql(BD, f'E-mails das ocorrências para {email_rui} (tabela EnvioEmail)', CONSULTA_ENVIOS.format(email=email_rui))
try:  # Mailpit: assuntos das mensagens recebidas pelo Rui
    with urllib.request.urlopen('http://127.0.0.1:8025/api/v1/messages', timeout=10) as r:
        saida = r.read().decode()
    caixa = [m['Subject'] for m in json.loads(saida).get('messages', []) if any(t['Address'] == email_rui for t in m['To'])]
except Exception:  # noqa: BLE001 - o Mailpit pode estar desligado neste ponto
    caixa = None
ensaio.log(f'Caixa de teste do Rui no Mailpit: {caixa}')
linhas = ensaio.exportar_registo_api(API, inicio)
ensaio.log(f'Exportados: {os.path.basename(BD)} (consulta e resultado) e {os.path.basename(API)} ({linhas} linhas)')
ensaio.log(f'Resultado: {resultado}')
