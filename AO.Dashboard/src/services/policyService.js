import api from './api';

export const policyService = {
  // Reglas de Políticas (RF-11)
  getRules: async (color = null) => {
    const params = color !== null && color !== undefined ? { color } : {};
    const response = await api.get('/policies', { params });
    return response.data;
  },
  createRule: async (ruleDto) => {
    const response = await api.post('/policies', ruleDto);
    return response.data;
  },
  updateRule: async (id, ruleDto) => {
    const response = await api.put(`/policies/${id}`, ruleDto);
    return response.data;
  },
  deleteRule: async (id) => {
    await api.delete(`/policies/${id}`);
  },

  // Diccionario Léxico / Vocabulario Multinomial Naive Bayes (RF-11)
  getTokens: async () => {
    const response = await api.get('/policies/tokens');
    return response.data;
  },
  upsertToken: async (tokenDto) => {
    const response = await api.post('/policies/tokens', tokenDto);
    return response.data;
  },
  deleteToken: async (id) => {
    await api.delete(`/policies/tokens/${id}`);
  },

  // Simulador unificado del pipeline de 5 niveles + Naive Bayes (RF-11)
  simulate: async (query) => {
    const response = await api.post('/policies/simulate', { query });
    return response.data;
  },

  // Bandeja de Revisión de Zona Gris (RF-12)
  getGrayZoneResources: async (macAddress = null, includeResolved = false) => {
    const params = { includeResolved };
    if (macAddress) params.macAddress = macAddress;
    const response = await api.get('/grayzone', { params });
    return response.data;
  },
  classifyGrayZoneResource: async (id, classifyDto) => {
    const response = await api.post(`/grayzone/${id}/classify`, classifyDto);
    return response.data;
  },
  deleteGrayZoneResource: async (id) => {
    await api.delete(`/grayzone/${id}`);
  }
};
