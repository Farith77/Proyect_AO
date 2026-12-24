import { useCallback, useEffect, useState } from 'react';
import { authService } from '../services/authService';
import api from '../services/api';
import { AuthContext } from './authContext';

export function AuthProvider({ children }) {
  const [status, setStatus] = useState(() =>
    authService.isAuthenticated() ? 'checking' : 'anonymous'
  );

  // Valida la sesión persistida al cargar la aplicación.
  useEffect(() => {
    if (status !== 'checking') return;
    let active = true;
    api.get('/auth/me')
      .then(() => { if (active) setStatus('authenticated'); })
      .catch(() => {
        if (active) {
          authService.logout();
          setStatus('anonymous');
        }
      });
    return () => { active = false; };
  }, [status]);

  // Sincroniza el estado cuando api.js recibe un 401 en cualquier petición.
  useEffect(() => {
    const handleUnauthorized = () => {
      authService.logout();
      setStatus('anonymous');
    };
    window.addEventListener('ao:unauthorized', handleUnauthorized);
    return () => window.removeEventListener('ao:unauthorized', handleUnauthorized);
  }, []);

  const completeAuth = useCallback((data) => {
    if (data?.token) {
      setStatus('authenticated');
    }
  }, []);

  const login = useCallback(async (email, password) => {
    const data = await authService.login(email, password);
    completeAuth(data);
    return data;
  }, [completeAuth]);

  const register = useCallback(async (email, password) => {
    const data = await authService.register(email, password);
    completeAuth(data);
    return data;
  }, [completeAuth]);

  const loginWithGoogleCredential = useCallback(async (credential) => {
    const data = await authService.loginWithGoogleCredential(credential);
    completeAuth(data);
    return data;
  }, [completeAuth]);

  const logout = useCallback(() => {
    authService.logout();
    setStatus('anonymous');
  }, []);

  return (
    <AuthContext.Provider value={{ status, login, register, loginWithGoogleCredential, logout }}>
      {children}
    </AuthContext.Provider>
  );
}
