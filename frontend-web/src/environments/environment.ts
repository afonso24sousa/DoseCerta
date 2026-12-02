/**
 * Configuração de produção: o frontend é servido no mesmo domínio HTTPS da API (RNF-002), sem CORS; por isso o endereço da API é relativo.
 */
export const environment = {
  apiBaseUrl: '/api/v1',
};
