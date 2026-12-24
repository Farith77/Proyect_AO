import axios from 'axios';

const TOKEN_KEY = 'ao_auth_token';
const USER_KEY = 'ao_auth_user';

const api = axios.create({
  baseURL: import.meta.env.VITE_API_URL || '/api',
  headers: {
    'Content-Type': 'application/json'
  }
});

// Interceptor para adjuntar automáticamente el token JWT en cada petición (RF-13)
api.interceptors.request.use((config) => {
  const token = localStorage.getItem(TOKEN_KEY);
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
});

api.interceptors.response.use(
  (response) => response,
  (error) => {
    const status = error?.response?.status;
    const requestUrl = error?.config?.url || '';
    const isAuthRequest =
      requestUrl.includes('/auth/login') ||
      requestUrl.includes('/auth/register') ||
      requestUrl.includes('/auth/google') ||
      requestUrl.includes('/auth/me');

    if (status === 401 && !isAuthRequest) {
      localStorage.removeItem(TOKEN_KEY);
      localStorage.removeItem(USER_KEY);
      // AuthContext escucha este evento y actualiza el estado de sesión sin recargar.
      window.dispatchEvent(new Event('ao:unauthorized'));
    }
    return Promise.reject(error);
  }
);

export default api;
