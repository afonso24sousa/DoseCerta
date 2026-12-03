"""DoseCerta (G07) - Funções comuns aos testes de resiliência da I087.

Os testes correm contra um ambiente local de ensaio igual ao de demonstração (deploy/azure/docker-compose.yml), com o
override testes-carga/docker-compose.resiliencia.yml (SMTP de teste). Os scripts controlam o SMTP e a API com o docker
compose e consultam a base de dados com o sqlcmd dentro do contentor do SQL Server (a palavra-passe fica no contentor,
nunca nos argumentos nem nos registos). Só dados fictícios (@exemplo.pt).
"""
import json
import os
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime, timezone

sys.stdout.reconfigure(encoding='utf-8')  # consola do Windows

PASTA_TESTES = os.path.dirname(os.path.abspath(__file__))
OVERRIDE = os.path.join(PASTA_TESTES, 'docker-compose.resiliencia.yml')
CTX = ssl.create_default_context()
CTX.check_hostname = False
CTX.verify_mode = ssl.CERT_NONE  # certificado local do Caddy (localhost); só no ambiente local de ensaio


class Ensaio:
    """Ambiente local de ensaio: URL base, pasta deploy/azure e ficheiro de registo."""

    def __init__(self, base, pasta_compose, registo):
        self.base = base.rstrip('/')
        self.pasta_compose = os.path.abspath(pasta_compose)
        self.registo = registo
        open(self.registo, 'w', encoding='utf-8').close()

    def log(self, texto):
        linha = f'{datetime.now(timezone.utc):%Y-%m-%d %H:%M:%S} UTC  {texto}'
        print(linha, flush=True)
        with open(self.registo, 'a', encoding='utf-8') as f:
            f.write(linha + '\n')

    def compose(self, *argumentos, entrada=None):
        return subprocess.run(
            ['docker', 'compose', '-f', 'docker-compose.yml', '-f', OVERRIDE, *argumentos],
            cwd=self.pasta_compose, input=entrada, capture_output=True, text=True, encoding='utf-8', check=True)

    def sql(self, consulta):
        """Executa a consulta na base de dados DoseCerta e devolve o resultado em texto (colunas separadas por |)."""
        return self.compose(
            'exec', '-T', 'sqlserver', 'sh', '-c',
            'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b '
            '-d DoseCerta -W -s "|" -i /dev/stdin',
            entrada='SET NOCOUNT ON;\n' + consulta + '\nGO\n').stdout.strip()

    def linhas_sql(self, consulta):
        """Linhas de dados do resultado (sem o cabeçalho nem a linha de traços)."""
        linhas = [x for x in self.sql(consulta).splitlines() if x.strip()]
        return [x.split('|') for x in linhas[2:]]

    def exportar_sql(self, ficheiro, titulo, consulta):
        """Grava a consulta e o resultado num ficheiro de resultados (evidência da verificação na base de dados)."""
        with open(ficheiro, 'a', encoding='utf-8') as f:
            f.write(f'-- {titulo}\n-- {datetime.now(timezone.utc):%Y-%m-%d %H:%M:%S} UTC\n{consulta.strip()}\n\n')
            f.write(self.sql(consulta) + '\n\n')

    def exportar_registo_api(self, ficheiro, desde, filtros=('e-mail', 'processo periódico')):
        """Grava as linhas do registo da API com os filtros (envios de e-mail e falhas do processo periódico)."""
        saida = self.compose('logs', '--no-color', '--timestamps', '--since', desde, 'api').stdout
        linhas = [x for x in saida.splitlines() if any(f in x for f in filtros)]
        with open(ficheiro, 'w', encoding='utf-8') as f:
            f.write('\n'.join(linhas) + '\n')
        return len(linhas)

    def pedido(self, metodo, caminho, corpo=None, token=None):
        dados = json.dumps(corpo).encode() if corpo is not None else None
        req = urllib.request.Request(f'{self.base}/api/v1{caminho}', data=dados, method=metodo)
        req.add_header('Content-Type', 'application/json')
        if token:
            req.add_header('Authorization', f'Bearer {token}')
        try:
            with urllib.request.urlopen(req, context=CTX, timeout=30) as r:
                texto = r.read().decode()
                return r.status, (json.loads(texto) if texto else None)
        except urllib.error.HTTPError as e:
            return e.code, e.read().decode()
        except (urllib.error.URLError, ConnectionError, TimeoutError) as e:
            return 0, str(e)

    def esperar_saude(self, limite_s=180):
        fim = time.time() + limite_s
        while time.time() < fim:
            try:
                with urllib.request.urlopen(f'{self.base}/saude', context=CTX, timeout=10) as r:
                    if r.status == 200:
                        return True
            except (urllib.error.URLError, ConnectionError, TimeoutError):
                pass
            time.sleep(2)
        return False

    def conta(self, prefixo, nome):
        """Regista uma conta fictícia nova e devolve (e-mail, token)."""
        sufixo = f'{int(time.time() * 1000)}'
        dados = {'nome': nome, 'email': f'{prefixo}.{sufixo}@exemplo.pt', 'palavraPasse': f'Teste{sufixo[-4:]}a1'}
        estado, _ = self.pedido('POST', '/auth/registo', dados)
        assert estado == 201, estado
        estado, sessao = self.pedido('POST', '/auth/login', {'email': dados['email'], 'palavraPasse': dados['palavraPasse']})
        assert estado == 200, estado
        return dados['email'], sessao['token']

    def ficha_com_cuidador(self, prefixo):
        """Ana (Cuidadora principal) cria uma ficha fictícia e associa o Rui como Cuidador.

        Devolve (ficha, token da Ana, e-mail do Rui, token do Rui).
        """
        _, ana = self.conta(f'{prefixo}-ana', 'Ana Fictícia')
        email_rui, rui = self.conta(f'{prefixo}-rui', 'Rui Fictício')
        estado, ficha = self.pedido('POST', '/fichas', {
            'nomeCompleto': 'Maria Fictícia Santos', 'dataNascimento': '1941-04-15', 'contactoEmergencia': '+351 910 000 003',
            'grauAutonomiaId': None, 'condicoesSaudeIds': [], 'alergiasIds': [], 'propria': False,
            'cuidadorPrincipal': {'eu': True}}, ana)
        assert estado == 201, (estado, ficha)
        ficha = ficha['id']
        estado, _ = self.pedido('POST', f'/fichas/{ficha}/convites', {'email': email_rui, 'papel': 'Cuidador', 'paraPrincipal': False}, ana)
        assert estado == 201, estado
        _, convites = self.pedido('GET', '/convites', token=rui)
        convite = next(c for c in convites if c['fichaId'] == ficha)
        estado, _ = self.pedido('POST', f"/convites/{convite['id']}/aceitacao", token=rui)
        assert estado in (200, 204), estado
        return ficha, ana, email_rui, rui

    def ocorrencia(self, token, ficha, descricao):
        instante = datetime.now(timezone.utc).replace(microsecond=0).isoformat()
        estado, corpo = self.pedido('POST', f'/fichas/{ficha}/ocorrencias', {'descricao': descricao, 'ocorridaEm': instante}, token)
        assert estado == 201, (estado, corpo)

    def envios_de_ocorrencias(self, email_destino):
        """Estado dos e-mails das notificações NovaOcorrencia para o destinatário, pela ordem de criação.

        Cada elemento: dict com estado, reenvios, criado, primeira, ultima e proxima tentativa (UTC, HH:MM:SS).
        """
        consulta = CONSULTA_ENVIOS.format(email=email_destino.replace("'", "''"))
        campos = ('estado', 'reenvios', 'criado', 'primeira', 'ultima', 'proxima')
        return [dict(zip(campos, (v.strip() for v in linha[2:]))) for linha in self.linhas_sql(consulta)]


CONSULTA_ENVIOS = """SELECT n.Tipo, LEFT(n.Mensagem, 40) AS Mensagem, e.Estado, e.Reenvios,
       CONVERT(char(8), e.CriadoEmUtc, 108) AS Criado, CONVERT(char(8), e.PrimeiraTentativaEmUtc, 108) AS Primeira,
       CONVERT(char(8), e.UltimaTentativaEmUtc, 108) AS Ultima, CONVERT(char(8), e.ProximaTentativaEmUtc, 108) AS Proxima
FROM dbo.EnvioEmail e JOIN dbo.Notificacao n ON n.Id = e.NotificacaoId
WHERE e.EnderecoDestino = '{email}' AND n.Tipo = 'NovaOcorrencia'
ORDER BY e.CriadoEmUtc;"""
