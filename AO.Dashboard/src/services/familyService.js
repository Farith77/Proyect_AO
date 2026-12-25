import api from './api';

export const familyService = {
  getMe: async () => {
    const response = await api.get('/family/me');
    return response.data;
  },
  createInvite: async () => {
    const response = await api.post('/family/invite');
    return response.data;
  },
  join: async (code) => {
    const response = await api.post('/family/join', { code });
    return response.data;
  },
  removeMember: async (userId) => {
    await api.delete(`/family/members/${userId}`);
  }
};
