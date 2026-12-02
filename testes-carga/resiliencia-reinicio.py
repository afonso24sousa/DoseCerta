"""DoseCerta (G07) - Teste de recuperação de eventos depois de reiniciar o backend (Issue I087; RNF-042).

Uma toma Grave por confirmar avisa os Cuidadores 30 minutos depois da hora prevista (RF-111, RF-112). O backend é
parado antes desse instante-limite e só volta depois dele: a notificação tem de ser criada no máximo 5 minutos depois
de o backend voltar a funcionar, e só uma vez (RNF-042, RNF-043). Só dados fictícios (@exemplo.pt).

Uso: python resiliencia-reinicio.py <url base> "<comando para parar a API>" "<comando para arrancar a API>" [registo]
        [<e-mail> <palavra-passe> <ficha>]
A ficha tem de existir antes da hora prevista da toma: o backend não gera tomas anteriores à criação da ficha
(Ficha.AtivaDesdeUtc). Por isso o teste usa uma conta e uma ficha fictícias já existentes (por omissão as dos dados
iniciais fictícios, ana@exemplo.pt e a ficha de Maria Fictícia Santos).
"""
import json
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime, timedelta, timezone
from zoneinfo import ZoneInfo

BASE = sys.argv[1].rstrip('/')
PARAR, ARRANCAR = sys.argv[2], sys.argv[3]
REGISTO = sys.argv[4] if len(sys.argv) > 4 else 'resiliencia-reinicio.log'
LISBOA = ZoneInfo('Europe/Lisbon')
sys.stdout.reconfigure(encoding='utf-8')  # consola do Windows
CTX = ssl.create_default_context()
CTX.check_hostname = False
CTX.verify_mode = ssl.CERT_NONE  # certificado local do Caddy (localhost)


def log(texto):
    linha = f'{datetime.now(timezone.utc):%H:%M:%S} UTC  {texto}'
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
        with urllib.request.urlopen(req, context=CTX, timeout=15) as r:
            texto = r.read().decode()
            return r.status, (json.loads(texto) if texto else None)
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode()
    except (urllib.error.URLError, ConnectionError, TimeoutError) as e:
        return 0, str(e)


def esperar_saude(limite_s=180):
    fim = time.time() + limite_s
    while time.time() < fim:
        try:
            with urllib.request.urlopen(f'{BASE}/saude', context=CTX, timeout=10) as r:
                if r.status == 200:
                    return True
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            pass
        time.sleep(2)
    return False


open(REGISTO, 'w', encoding='utf-8').close()
EMAIL = sys.argv[5] if len(sys.argv) > 7 else 'ana@exemplo.pt'
PALAVRA_PASSE = sys.argv[6] if len(sys.argv) > 7 else 'Demo2026x'
FICHA = sys.argv[7] if len(sys.argv) > 7 else '00000000-0000-4000-8000-000000000101'
estado, sessao = pedido('POST', '/auth/login', {'email': EMAIL, 'palavraPasse': PALAVRA_PASSE})
assert estado == 200, (estado, sessao)
token = sessao['token']
ficha = {'id': FICHA}

agora_lx = datetime.now(LISBOA)
prevista = (agora_lx - timedelta(minutes=27)).replace(second=0, microsecond=0)
assert prevista.date() == agora_lx.date(), 'Perto da meia-noite: repetir mais tarde'
limite = prevista + timedelta(minutes=30)
MEDICAMENTO = f'Insulina Reinicio {int(time.time())}'
estado, corpo = pedido('POST', f"/fichas/{ficha['id']}/tratamentos", {
    'medicamento': MEDICAMENTO, 'dose': '10 UI', 'grauImportancia': 'Grave',
    'dataInicio': f'{agora_lx:%Y-%m-%d}', 'dataFim': f'{agora_lx:%Y-%m-%d}', 'horarios': [f'{prevista:%H:%M}']}, token)
assert estado == 201, (estado, corpo)
log(f'Toma Grave prevista às {prevista:%H:%M} (Lisboa); instante-limite dos Cuidadores às {limite:%H:%M:%S}')

subprocess.run(PARAR, shell=True, check=True, capture_output=True)
log('Backend parado (antes do instante-limite)')
espera = (limite - datetime.now(LISBOA)).total_seconds() + 5 * 60
log(f'Backend parado durante o instante-limite; volta {int(espera)} s depois de agora')
time.sleep(max(espera, 0))
subprocess.run(ARRANCAR, shell=True, check=True, capture_output=True)
assert esperar_saude(), 'O backend não voltou a responder'
reinicio = time.time()
log('Backend de volta (/saude 200)')

criada = None
while time.time() - reinicio < 10 * 60:
    estado, lista = pedido('GET', '/notificacoes', token=token)
    if estado == 200:
        da_toma = [n for n in lista if MEDICAMENTO in json.dumps(n, ensure_ascii=False)]
        if da_toma:
            criada = time.time() - reinicio
            log(f'Notificação criada {int(criada)} s depois do reinício: {da_toma[0].get("tipo")} '
                f'criadaEm {da_toma[0].get("criadaEm")}; {len(da_toma)} notificação(ões) desta toma')
            break
    time.sleep(10)

time.sleep(60)
_, lista = pedido('GET', '/notificacoes', token=token)
repetidas = len([n for n in lista if MEDICAMENTO in json.dumps(n, ensure_ascii=False)])
log(f'Resultado: criada {"em " + str(int(criada)) + " s" if criada is not None else "NÃO"} '
    f'(alvo ≤ 300 s); notificações desta toma 1 min depois: {repetidas} (alvo 1, RNF-043)')
