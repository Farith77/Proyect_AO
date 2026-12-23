import api from './api';

export const walletService = {
  getWallet: async (macAddress) => {
    const response = await api.get(`/wallet/${encodeURIComponent(macAddress)}`);
    return response.data;
  },

  updateParameters: async (macAddress, paramsDto) => {
    const response = await api.put(`/wallet/${encodeURIComponent(macAddress)}/parameters`, paramsDto);
    return response.data;
  },

  forceUnlock: async (macAddress, grantedSeconds = 900, reason = 'Desbloqueo remoto de emergencia del Tutor') => {
    const response = await api.post(`/wallet/${encodeURIComponent(macAddress)}/force-unlock`, {
      grantedSeconds,
      reason
    });
    return response.data;
  }
};
