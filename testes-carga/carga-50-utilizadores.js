// DoseCerta (G07) - Teste de carga da RNF-015 (Issue I087): 50 utilizadores virtuais durante 1 hora (Backlog de Projeto
// m4 v03), cada um a alternar, de 10 em 10 segundos, entre consultar a lista diária (OP-50) e confirmar uma toma (OP-33).
// Alvos: OP-50 com p95 <= 2 s (RNF-010); OP-33 com p95 <= 1 s (RNF-011); 0% de respostas 5xx (RNF-015).
//
// Dados (CR2, só fictícios, @exemplo.pt): no setup, 50 contas, cada uma com 2 fichas (100 fichas) e, em cada ficha,
// 5 medicações Leves com TOMAS_POR_MEDICACAO tomas hoje (por omissão 18: 180 itens na lista diária de cada utilizador,
// uma toma por cada confirmação de 1 hora; ver O4 da revisão). As horas das tomas começam 5 minutos depois do arranque,
// porque o backend não gera tomas anteriores à criação da ficha. No teardown, as tomas que ficarem por confirmar são
// confirmadas, para não gerarem notificações de atraso no ambiente de demonstração. As palavras-passe são geradas ao acaso.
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
const DURACAO = __ENV.DURACAO || '1h';
const RESUMO = __ENV.RESUMO || '/carga/resultados/k6-resumo.json';
const TOMAS_POR_MEDICACAO = Number(__ENV.TOMAS_POR_MEDICACAO || 18);
const CABECALHOS = { 'Content-Type': 'application/json' };

const errosServidor = new Rate('erros_servidor');
const confirmacoesRecusadas = new Counter('confirmacoes_recusadas');
const semTomaConfirmavel = new Counter('sem_toma_confirmavel');

export const options = {
  setupTimeout: '15m',
  teardownTimeout: '10m',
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

// Horas HH:mm das tomas: a partir de 5 minutos depois de agora (hora de Lisboa, que em dezembro coincide com a UTC),
// espaçadas para caberem até às 23:59.
function horasDasTomas() {
  const agora = new Date();
  const inicio = agora.getUTCHours() * 60 + agora.getUTCMinutes() + 5;
  const passo = Math.max(1, Math.floor((23 * 60 + 59 - inicio) / TOMAS_POR_MEDICACAO));
  if (inicio + passo * (TOMAS_POR_MEDICACAO - 1) > 23 * 60 + 59) {
    throw new Error('Sem tempo até às 23:59 para as tomas de hoje: arrancar mais cedo ou reduzir TOMAS_POR_MEDICACAO.');
  }
  const horas = [];
  for (let t = 0; t < TOMAS_POR_MEDICACAO; t++) {
    const minuto = inicio + t * passo;
    horas.push(`${String(Math.floor(minuto / 60)).padStart(2, '0')}:${String(minuto % 60).padStart(2, '0')}`);
  }
  return horas;
}

function palavraPasseAoAcaso() {
  return `Carga${Math.random().toString(36).slice(2, 12)}a1x`;
}

export function setup() {
  const carimbo = Date.now();
  const contas = [];
  for (let i = 0; i < UTILIZADORES; i++) {
    contas.push({ nome: `Cuidador Carga ${i + 1}`, email: `carga-i087.${carimbo}.${i}@exemplo.pt`, palavraPasse: palavraPasseAoAcaso() });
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

  const horarios = horasDasTomas();
  const pedidosTratamentos = [];
  fichas.forEach((fichaId, k) => {
    const token = tokens[Math.floor(k / 2)];
    for (let m = 0; m < 5; m++) {
      pedidosTratamentos.push(json('POST', `${BASE}/fichas/${fichaId}/tratamentos`, {
        medicamento: `Medicamento Fictício ${m + 1}`, dose: '1 comprimido', grauImportancia: 'Leve',
        dataInicio: HOJE, dataFim: HOJE, horarios,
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

// Confirma as tomas que ficaram por confirmar (fora das métricas: etiqueta op=limpeza).
export function teardown(dados) {
  let confirmadas = 0;
  for (const token of dados.tokens) {
    const auth = { headers: { Authorization: `Bearer ${token}` }, tags: { op: 'limpeza' } };
    const lista = http.get(`${BASE}/lista-diaria?data=${HOJE}`, auth);
    if (lista.status !== 200) {
      continue;
    }
    const pendentes = lista.json().filter((it) => it.tipo === 'Toma' && it.confirmavel && it.estado === 'Pendente');
    for (const toma of pendentes) {
      if (http.post(`${BASE}/tomas/${toma.id}/confirmacao`, null, auth).status === 200) {
        confirmadas++;
      }
    }
  }
  console.log(`teardown: ${confirmadas} tomas por confirmar confirmadas no fim`);
}

export function handleSummary(resumo) {
  // O resumo do k6 inclui o que o setup() devolve (os tokens de sessão): nunca o gravar.
  delete resumo.setup_data;
  return {
    [RESUMO]: JSON.stringify(resumo, null, 2),
    stdout: `\n${JSON.stringify({
      lista_diaria_p95_ms: resumo.metrics['http_req_duration{op:lista_diaria}']?.values['p(95)'],
      confirmar_toma_p95_ms: resumo.metrics['http_req_duration{op:confirmar_toma}']?.values['p(95)'],
      erros_servidor: resumo.metrics.erros_servidor?.values.rate,
      pedidos: resumo.metrics.http_reqs?.values.count,
    }, null, 2)}\n`,
  };
}
