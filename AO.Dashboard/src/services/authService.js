import api from './api';

const TOKEN_KEY = 'ao_auth_token';
const USER_KEY = 'ao_auth_user';

export const authService = {
  login: async (username, password) => {
    const response = await api.post('/auth/login', { username, password });
    const data = response.data;
    authService._persistSession(data);
    return data;
  },

  register: async (username, password, displayName) => {
    const response = await api.post('/auth/register', { username, password, displayName });
    const data = response.data;
    authService._persistSession(data);
    return data;
  },

  loginWithGoogleCredential: async (credential) => {
    const response = await api.post('/auth/google', { credential });
    const data = response.data;
    authService._persistSession(data);
    return data;
  },

  _persistSession: (data) => {
    if (data?.token) {
      localStorage.setItem(TOKEN_KEY, data.token);
      localStorage.setItem(USER_KEY, JSON.stringify({
        username: data.username,
        role: data.role,
        displayName: data.displayName,
        expiresAtUtc: data.expiresAtUtc
      }));
    }
  },

  logout: () => {
    localStorage.removeItem(TOKEN_KEY);
    localStorage.removeItem(USER_KEY);
  },

  getCurrentUser: () => {
    try {
      const raw = localStorage.getItem(USER_KEY);
      if (!raw) return null;
      return JSON.parse(raw);
    } catch {
      return null;
    }
  },

  getToken: () => localStorage.getItem(TOKEN_KEY),

  isAuthenticated: () => {
    const token = localStorage.getItem(TOKEN_KEY);
    const user = authService.getCurrentUser();
    if (!token || !user) return false;
    if (user.expiresAtUtc) {
      const exp = Date.parse(user.expiresAtUtc);
      if (!Number.isNaN(exp) && exp <= Date.now()) {
        authService.logout();
        return false;
      }
    }
    return true;
  },

  isTutor: () => {
    const user = authService.getCurrentUser();
    return user?.role === 'Tutor';
  }
};
