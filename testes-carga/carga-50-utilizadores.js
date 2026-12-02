// DoseCerta (G07) - Teste de carga da RNF-015 (Issue I087): 50 utilizadores virtuais durante 10 minutos, cada um a
// alternar, de 10 em 10 segundos, entre consultar a lista diária (OP-50) e confirmar uma toma (OP-33).
// Alvos: OP-50 com p95 <= 2 s (RNF-010); OP-33 com p95 <= 1 s (RNF-011); 0% de respostas 5xx (RNF-015).
//
// Dados (CR2, só fictícios, @exemplo.pt): no setup, 50 contas, cada uma com 2 fichas (100 fichas) e, em cada ficha,
// 5 medicações com 3 tomas hoje (30 itens na lista diária de cada utilizador; 30 tomas para as 30 confirmações).
//
// Uso (com o k6 em contentor):
//   docker run --rm -v "<pasta>:/carga" -e URL_BASE=https://<domínio> -e HOJE=AAAA-MM-DD \
//     grafana/k6:0.57.0 run /carga/carga-50-utilizadores.js
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate } from 'k6/metrics';

const BASE = `${__ENV.URL_BASE}/api/v1`;
const HOJE = __ENV.HOJE;
const UTILIZADORES = Number(__ENV.UTILIZADORES || 50);
const DURACAO = __ENV.DURACAO || '10m';
const CABECALHOS = { 'Content-Type': 'application/json' };

const errosServidor = new Rate('erros_servidor');
const confirmacoesRecusadas = new Counter('confirmacoes_recusadas');
const semTomaConfirmavel = new Counter('sem_toma_confirmavel');

export const options = {
  setupTimeout: '15m',
  scenarios: {
    rnf015: { executor: 'constant-vus', vus: UTILIZADORES, duration: DURACAO, gracefulStop: '30s' },
  },
  thresholds: {
    'http_req_duration{op:lista_diaria}': ['p(95)<2000'],
    'http_req_duration{op:confirmar_toma}': ['p(95)<1000'],
    erros_servidor: ['rate==0'],
  },
  summaryTrendStats: ['avg', 'min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max', 'count'],
};

function json(metodo, url, corpo, token, op) {
  const cabecalhos = token ? { ...CABECALHOS, Authorization: `Bearer ${token}` } : CABECALHOS;
  return [metodo, url, corpo === undefined ? null : JSON.stringify(corpo), { headers: cabecalhos, tags: { op } }];
}

function lote(pedidos) {
  const respostas = http.batch(pedidos);
  respostas.forEach((r, i) => {
    if (r.status === 0 || r.status >= 300) {
      throw new Error(`Preparação falhou (${pedidos[i][1]}): ${r.status} ${r.body}`);
    }
  });
  return respostas;
}

export function setup() {
  const carimbo = Date.now();
  const contas = [];
  for (let i = 0; i < UTILIZADORES; i++) {
    contas.push({ nome: `Cuidador Carga ${i + 1}`, email: `carga-i087.${carimbo}.${i}@exemplo.pt`, palavraPasse: `Carga${i}a1x` });
  }
  lote(contas.map((c) => json('POST', `${BASE}/auth/registo`, c, null, 'preparacao')));
  const tokens = lote(
    contas.map((c) => json('POST', `${BASE}/auth/login`, { email: c.email, palavraPasse: c.palavraPasse }, null, 'preparacao')),
  ).map((r) => r.json('token'));

  const pedidosFichas = [];
  tokens.forEach((token, i) => {
    for (const f of [1, 2]) {
      pedidosFichas.push(json('POST', `${BASE}/fichas`, {
        nomeCompleto: `Utente Fictício ${i + 1}.${f}`, dataNascimento: '1940-01-01', contactoEmergencia: '+351 910 000 000',
        grauAutonomiaId: null, condicoesSaudeIds: [], alergiasIds: [], propria: false, cuidadorPrincipal: { eu: true },
      }, token, 'preparacao'));
    }
  });
  const fichas = lote(pedidosFichas).map((r) => r.json('id'));

  const pedidosTratamentos = [];
  fichas.forEach((fichaId, k) => {
    const token = tokens[Math.floor(k / 2)];
    for (let m = 0; m < 5; m++) {
      const hora = 18 + m;
      pedidosTratamentos.push(json('POST', `${BASE}/fichas/${fichaId}/tratamentos`, {
        medicamento: `Medicamento Fictício ${m + 1}`, dose: '1 comprimido', grauImportancia: m === 0 ? 'Grave' : 'Leve',
        dataInicio: HOJE, dataFim: HOJE, horarios: [`${hora}:10`, `${hora}:30`, `${hora}:50`],
      }, token, 'preparacao'));
    }
  });
  for (let i = 0; i < pedidosTratamentos.length; i += 100) {
    lote(pedidosTratamentos.slice(i, i + 100));
  }
  return { tokens };
}

export default function (dados) {
  const token = dados.tokens[(__VU - 1) % dados.tokens.length];
  const auth = { headers: { Authorization: `Bearer ${token}` } };

  const lista = http.get(`${BASE}/lista-diaria?data=${HOJE}`, { ...auth, tags: { op: 'lista_diaria' } });
  errosServidor.add(lista.status >= 500);
  check(lista, { 'lista diária 200': (r) => r.status === 200 });
  sleep(10);

  const itens = lista.status === 200 ? lista.json() : [];
  const toma = itens.find((it) => it.tipo === 'Toma' && it.confirmavel && it.estado === 'Pendente');
  if (toma) {
    const r = http.post(`${BASE}/tomas/${toma.id}/confirmacao`, null, { ...auth, tags: { op: 'confirmar_toma' } });
    errosServidor.add(r.status >= 500);
    if (r.status !== 200) {
      confirmacoesRecusadas.add(1);
    }
    check(r, { 'confirmação 200': (x) => x.status === 200 });
  } else {
    semTomaConfirmavel.add(1);
  }
  sleep(10);
}

export function handleSummary(resumo) {
  return {
    '/carga/resultados/k6-resumo.json': JSON.stringify(resumo, null, 2),
    stdout: `\n${JSON.stringify({
      lista_diaria_p95_ms: resumo.metrics['http_req_duration{op:lista_diaria}']?.values['p(95)'],
      confirmar_toma_p95_ms: resumo.metrics['http_req_duration{op:confirmar_toma}']?.values['p(95)'],
      erros_servidor: resumo.metrics.erros_servidor?.values.rate,
      pedidos: resumo.metrics.http_reqs?.values.count,
    }, null, 2)}\n`,
  };
}
