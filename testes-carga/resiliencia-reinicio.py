"""DoseCerta (G07) - Teste de recuperação de eventos depois de reiniciar o backend (Issue I087; RNF-042, RNF-043).

Uma toma Grave por confirmar avisa os Cuidadores 30 minutos depois da hora prevista (RF-111, RF-112). O backend é
parado antes desse instante-limite e só volta depois dele: a notificação tem de ser criada no máximo 5 minutos depois
de o backend voltar a funcionar, e só uma vez (RNF-042, RNF-043). Só dados fictícios (@exemplo.pt).

Corre contra o ambiente local de ensaio (deploy/azure com o override docker-compose.resiliencia.yml): o script para e
arranca a API com o docker compose e verifica as notificações da toma na base de dados (exportadas para resultados/).

Uso: python resiliencia-reinicio.py <url base> <pasta deploy/azure> [<e-mail> <palavra-passe> <ficha>]
A ficha tem de existir antes da hora prevista da toma: o backend não gera tomas anteriores à criação da ficha
(Ficha.AtivaDesdeUtc). Por isso o teste usa uma conta e uma ficha fictícias já existentes (por omissão as dos dados
iniciais fictícios, ana@exemplo.pt e a ficha de Maria Fictícia Santos).
"""
import json
import os
import sys
import time
from datetime import datetime, timedelta
from zoneinfo import ZoneInfo

from comum import PASTA_TESTES, Ensaio

NOME = 'resiliencia-reinicio'
LISBOA = ZoneInfo('Europe/Lisbon')
RESULTADOS = os.path.join(PASTA_TESTES, 'resultados')
BD = os.path.join(RESULTADOS, f'{NOME}-bd.txt')
ensaio = Ensaio(sys.argv[1], sys.argv[2], os.path.join(RESULTADOS, f'{NOME}.log'))
open(BD, 'w', encoding='utf-8').close()
EMAIL = sys.argv[3] if len(sys.argv) > 5 else 'ana@exemplo.pt'
PALAVRA_PASSE = sys.argv[4] if len(sys.argv) > 5 else 'Demo2026x'
FICHA = sys.argv[5] if len(sys.argv) > 5 else '00000000-0000-4000-8000-000000000101'

estado, sessao = ensaio.pedido('POST', '/auth/login', {'email': EMAIL, 'palavraPasse': PALAVRA_PASSE})
assert estado == 200, (estado, sessao)
token = sessao['token']

agora_lx = datetime.now(LISBOA)
prevista = (agora_lx - timedelta(minutes=27)).replace(second=0, microsecond=0)
assert prevista.date() == agora_lx.date(), 'Perto da meia-noite: repetir mais tarde'
limite = prevista + timedelta(minutes=30)
MEDICAMENTO = f'Insulina Reinicio {int(time.time())}'
estado, corpo = ensaio.pedido('POST', f'/fichas/{FICHA}/tratamentos', {
    'medicamento': MEDICAMENTO, 'dose': '10 UI', 'grauImportancia': 'Grave',
    'dataInicio': f'{agora_lx:%Y-%m-%d}', 'dataFim': f'{agora_lx:%Y-%m-%d}', 'horarios': [f'{prevista:%H:%M}']}, token)
assert estado == 201, (estado, corpo)
ensaio.log(f'Toma Grave de «{MEDICAMENTO}» prevista às {prevista:%H:%M} (Lisboa) na ficha {FICHA}; '
           f'instante-limite dos Cuidadores às {limite:%H:%M:%S}')

ensaio.compose('stop', 'api')
ensaio.log('Backend (API) parado antes do instante-limite: docker compose stop api')
espera = (limite - datetime.now(LISBOA)).total_seconds() + 5 * 60
ensaio.log(f'O instante-limite passa com o backend parado; a API volta {int(espera)} s depois de agora')
time.sleep(max(espera, 0))
ensaio.compose('start', 'api')
assert ensaio.esperar_saude(), 'O backend não voltou a responder'
reinicio = time.time()
ensaio.log('Backend de volta: docker compose start api e /saude 200')

criada = None
while time.time() - reinicio < 10 * 60:
    estado, lista = ensaio.pedido('GET', '/notificacoes', token=token)
    if estado == 200:
        da_toma = [n for n in lista if MEDICAMENTO in json.dumps(n, ensure_ascii=False)]
        if da_toma:
            criada = time.time() - reinicio
            ensaio.log(f'Notificação no histórico (OP-51) {int(criada)} s depois do /saude 200: {da_toma[0].get("tipo")} '
                       f'criadaEm {da_toma[0].get("criadaEm")}')
            break
    time.sleep(10)

time.sleep(60)
CONSULTA = f"""SELECT n.Tipo, u.Email AS Destinatario, CONVERT(char(8), t.PrevistaEmUtc, 108) AS TomaPrevista,
       CONVERT(char(8), n.InstanteLimiteUtc, 108) AS InstanteLimite, CONVERT(char(8), n.CriadaEmUtc, 108) AS CriadaEm
FROM dbo.Notificacao n
JOIN dbo.Toma t ON t.Id = n.ReferenciaId
JOIN dbo.Tratamento tr ON tr.Id = t.TratamentoId
JOIN dbo.Utilizador u ON u.Id = n.DestinatarioId
WHERE tr.Medicamento = '{MEDICAMENTO}'
ORDER BY n.CriadaEmUtc;"""
ensaio.exportar_sql(BD, 'Notificações da toma do teste (1 minuto depois da primeira), para todos os destinatários', CONSULTA)
linhas = ensaio.linhas_sql(CONSULTA)
para_ana = [x for x in linhas if x[1].strip() == EMAIL and x[0].strip() == 'TomaEmAtraso']
ensaio.log(f'Base de dados: {len(linhas)} notificação(ões) da toma; TomaEmAtraso para {EMAIL}: {len(para_ana)} '
           f'({", ".join("criada às " + x[4].strip() + " com limite " + x[3].strip() for x in para_ana)})')
ensaio.log(f'Resultado: criada {"em " + str(int(criada)) + " s" if criada is not None else "NÃO"} depois do reinício '
           f'(alvo ≤ 300 s, RNF-042); TomaEmAtraso para {EMAIL}: {len(para_ana)} (alvo 1, RNF-043); '
           f'exportado em {os.path.basename(BD)}')
