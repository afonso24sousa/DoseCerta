"""DoseCerta (G07) - Teste de resiliência do envio dos e-mails de notificação (Issue I087; RF-118, RF-119, RF-141).

Corre contra um ambiente com um SMTP de teste controlado (por exemplo o Mailpit do docker-compose.override.yml do
ensaio local), que começa DESLIGADO. Só dados fictícios (@exemplo.pt).

Cenário (tempos aproximados, com o processo periódico a correr de 30 em 30 s):
  t0       A Ana regista a ocorrência N1 na ficha onde o Rui é Cuidador: a notificação existe na aplicação mesmo com o
           SMTP em baixo (RF-141); o e-mail fica Pendente e a 1.ª tentativa falha.
  t0+6min  Ocorrência N2, também com o SMTP em baixo.
  ~t0+15   N1 esgota os 3 reenvios (t0+5, +10, +15) e fica NaoEntregue (RF-118, RF-119).
           Nesse momento o script liga o SMTP (comando LIGAR_SMTP).
  ~t0+16   O reenvio seguinte de N2 é entregue (RF-118, CA2: serviço disponível antes da tentativa seguinte).

Uso: python resiliencia-emails.py <url base> "<comando para ligar o SMTP>" [ficheiro de registo] [--so-ca2]
  --so-ca2  só a segunda parte (RF-118, CA2): uma notificação com o SMTP em baixo, o SMTP ligado depois da 1.ª
            tentativa falhada e a entrega no reenvio seguinte (cerca de 6 minutos).
"""
import json
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime, timezone

BASE = sys.argv[1].rstrip('/')
LIGAR_SMTP = sys.argv[2]
REGISTO = sys.argv[3] if len(sys.argv) > 3 else 'resiliencia-emails.log'
SO_CA2 = '--so-ca2' in sys.argv
sys.stdout.reconfigure(encoding='utf-8')  # consola do Windows
CTX = ssl.create_default_context()
CTX.check_hostname = False
CTX.verify_mode = ssl.CERT_NONE  # certificado local do Caddy (localhost); no ambiente publicado o certificado é válido


def agora():
    return datetime.now(timezone.utc).strftime('%H:%M:%S')


def log(texto):
    linha = f'{agora()} UTC  {texto}'
    print(linha, flush=True)
    with open(REGISTO, 'a', encoding='utf-8') as f:
        f.write(linha + '\n')


def pedido(metodo, caminho, corpo=None, token=None):
    dados = json.dumps(corpo).encode() if corpo is not None else None
    req = urllib.request.Request(f'{BASE}/api/v1{caminho}', data=dados, method=metodo)
    req.add_header('Content-Type', 'application/json')
    if token:
        req.add_header('Authorization', f'Bearer {token}')
    try:
        with urllib.request.urlopen(req, context=CTX, timeout=30) as r:
            texto = r.read().decode()
            return r.status, (json.loads(texto) if texto else None)
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode()


def conta(prefixo, nome):
    sufixo = f'{int(time.time() * 1000)}'
    dados = {'nome': nome, 'email': f'{prefixo}.{sufixo}@exemplo.pt', 'palavraPasse': f'Teste{sufixo[-4:]}a1'}
    estado, _ = pedido('POST', '/auth/registo', dados)
    assert estado == 201, estado
    estado, sessao = pedido('POST', '/auth/login', {'email': dados['email'], 'palavraPasse': dados['palavraPasse']})
    assert estado == 200, estado
    return dados['email'], sessao['token']


def ocorrencia(token, ficha, descricao):
    instante = datetime.now(timezone.utc).replace(microsecond=0).isoformat()
    estado, corpo = pedido('POST', f'/fichas/{ficha}/ocorrencias', {'descricao': descricao, 'ocorridaEm': instante}, token)
    assert estado == 201, (estado, corpo)


def notificacoes(token):
    estado, corpo = pedido('GET', '/notificacoes', token=token)
    assert estado == 200, (estado, corpo)
    return corpo


def estado_de(lista, chave):
    """Estado do e-mail de N1 (1.ª) ou N2 (2.ª) notificação NovaOcorrencia, pela ordem de criação."""
    ocorrencias = sorted((n for n in lista if n.get('tipo') == 'NovaOcorrencia'), key=lambda n: n.get('criadaEm') or '')
    indice = 0 if chave == 'N1' else 1
    return ocorrencias[indice].get('email') if len(ocorrencias) > indice else None


open(REGISTO, 'w', encoding='utf-8').close()
log(f'Início do teste de resiliência contra {BASE} (SMTP desligado)')
email_ana, ana = conta('resiliencia-ana', 'Ana Fictícia')
email_rui, rui = conta('resiliencia-rui', 'Rui Fictício')
estado, ficha = pedido('POST', '/fichas', {
    'nomeCompleto': 'Maria Fictícia Santos', 'dataNascimento': '1941-04-15', 'contactoEmergencia': '+351 910 000 003',
    'grauAutonomiaId': None, 'condicoesSaudeIds': [], 'alergiasIds': [], 'propria': False,
    'cuidadorPrincipal': {'eu': True}}, ana)
assert estado == 201, (estado, ficha)
ficha = ficha['id']
estado, _ = pedido('POST', f'/fichas/{ficha}/convites', {'email': email_rui, 'papel': 'Cuidador', 'paraPrincipal': False}, ana)
assert estado == 201, estado
_, convites = pedido('GET', '/convites', token=rui)
convite = next(c for c in convites if c['fichaId'] == ficha)
estado, _ = pedido('POST', f"/convites/{convite['id']}/aceitacao", token=rui)
assert estado in (200, 204), estado
log('Contas fictícias, ficha e associação do Rui como Cuidador criadas')

N1, N2 = 'Queda ligeira sem lesões (N1).', 'Recusou o almoço (N2).'
if SO_CA2:
    time.sleep(40)  # a notificação ConviteRecebido do convite também fica pendente; é a NovaOcorrencia que conta
    ocorrencia(ana, ficha, N1)
    t0 = time.time()
    log('CA2: ocorrência registada pela Ana com o SMTP desligado')
    time.sleep(45)  # processo periódico de 30 s: a 1.ª tentativa já falhou
    log(f'CA2: e-mail da notificação = {estado_de(notificacoes(rui), "N1")} depois da 1.ª tentativa (SMTP desligado)')
    subprocess.run(LIGAR_SMTP, shell=True, check=True, capture_output=True)
    log('CA2: SMTP ligado antes do 1.º reenvio')
    estado = None
    while time.time() - t0 < 12 * 60:
        novo = estado_de(notificacoes(rui), 'N1')
        if novo != estado:
            log(f'CA2: e-mail {estado} -> {novo} (t0 + {int(time.time() - t0)} s)')
            estado = novo
        if estado == 'Enviado':
            break
        time.sleep(15)
    log(f'Resultado CA2: e-mail = {estado} (esperado Enviado no reenvio seguinte)')
    sys.exit(0)

ocorrencia(ana, ficha, N1)
t0 = time.time()
log('N1 registada pela Ana')
time.sleep(5)
lista = notificacoes(rui)
log(f'RF-141: notificação N1 no histórico do Rui = {estado_de(lista, "N1") is not None}; e-mail = {estado_de(lista, "N1")}')
log('Notificações do Rui: ' + json.dumps([{k: n.get(k) for k in ("tipo", "email", "criadaEm")} for n in lista], ensure_ascii=False))

anterior = {}
n2_criada = False
smtp_ligado = False
while time.time() - t0 < 40 * 60:
    if not n2_criada and time.time() - t0 >= 6 * 60:
        ocorrencia(ana, ficha, N2)
        n2_criada = True
        log('N2 registada pela Ana (SMTP ainda desligado)')
    lista = notificacoes(rui)
    for chave in ('N1', 'N2'):
        e = estado_de(lista, chave)
        if e is not None and e != anterior.get(chave):
            log(f'{chave}: e-mail {anterior.get(chave)} -> {e} (t0 + {int(time.time() - t0)} s)')
            anterior[chave] = e
    if not smtp_ligado and anterior.get('N1') == 'NaoEntregue':
        subprocess.run(LIGAR_SMTP, shell=True, check=True, capture_output=True)
        smtp_ligado = True
        log('SMTP ligado (depois de N1 ficar NaoEntregue)')
    if anterior.get('N2') == 'Enviado':
        break
    time.sleep(20)

log(f'Resultado: N1 = {anterior.get("N1")} (esperado NaoEntregue); N2 = {anterior.get("N2")} (esperado Enviado)')
