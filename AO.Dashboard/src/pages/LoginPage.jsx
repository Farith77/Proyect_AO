import { useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Shield, Lock, UserPlus, Mail, LogIn } from 'lucide-react';
import { useAuth } from '../context/authContext';

const GOOGLE_CLIENT_ID =
  import.meta.env.VITE_GOOGLE_CLIENT_ID ||
  '157187721471-vpv1s2r8eu2i5j56cr3usk9t0hk1be9e.apps.googleusercontent.com';

function extractErrorMessage(err, fallback) {
  if (!err?.response) {
    return 'No se pudo conectar con el servidor. Revisa VITE_API_URL y los orígenes CORS en Render.';
  }
  const data = err.response.data;
  if (typeof data === 'string' && data.trim()) return data;
  return data?.message || fallback;
}

function loadGoogleScript() {
  if (window.google?.accounts?.id) return Promise.resolve();
  if (window.__aoGoogleScriptPromise) return window.__aoGoogleScriptPromise;

  window.__aoGoogleScriptPromise = new Promise((resolve, reject) => {
    const existing = document.querySelector('script[data-ao-google-gsi="true"]');
    if (existing) {
      existing.addEventListener('load', () => resolve());
      existing.addEventListener('error', () => reject(new Error('No se pudo cargar Google.')));
      return;
    }

    const script = document.createElement('script');
    script.src = 'https://accounts.google.com/gsi/client';
    script.async = true;
    script.defer = true;
    script.dataset.aoGoogleGsi = 'true';
    script.onload = () => resolve();
    script.onerror = () => reject(new Error('No se pudo cargar Google.'));
    document.head.appendChild(script);
  });

  return window.__aoGoogleScriptPromise;
}

export default function LoginPage() {
  const navigate = useNavigate();
  const { login, register, loginWithGoogleCredential } = useAuth();
  const googleButtonRef = useRef(null);
  const [mode, setMode] = useState('login'); // 'login' | 'register'
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [isLoading, setIsLoading] = useState(false);
  const [googleReady, setGoogleReady] = useState(false);

  useEffect(() => {
    let cancelled = false;

    async function setupGoogle() {
      try {
        await loadGoogleScript();
        if (cancelled || !window.google?.accounts?.id || !googleButtonRef.current) return;

        window.google.accounts.id.initialize({
          client_id: GOOGLE_CLIENT_ID,
          callback: async (response) => {
            if (!response?.credential) {
              setError('No se recibió la credencial de Google.');
              return;
            }
            setError('');
            setIsLoading(true);
            try {
              await loginWithGoogleCredential(response.credential);
              navigate('/');
            } catch (err) {
              setError(extractErrorMessage(err, 'No se pudo iniciar sesión con Google.'));
            } finally {
              setIsLoading(false);
            }
          }
        });

        googleButtonRef.current.innerHTML = '';
        window.google.accounts.id.renderButton(googleButtonRef.current, {
          theme: 'outline',
          size: 'large',
          shape: 'pill',
          text: 'continue_with',
          width: 360
        });
        setGoogleReady(true);
      } catch {
        // Google script unavailable (offline/adblock) - normal login still works.
        setGoogleReady(false);
      }
    }

    setupGoogle();
    return () => {
      cancelled = true;
    };
  }, [navigate, loginWithGoogleCredential]);

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError('');
    setIsLoading(true);
    try {
      if (mode === 'register') {
        // La cuenta se crea con rol Tutor y la sesión queda iniciada automáticamente.
        await register(email.trim(), password);
      } else {
        await login(email.trim(), password);
      }
      navigate('/');
    } catch (err) {
      if (mode === 'register') {
        setError(extractErrorMessage(err, 'No se pudo crear la cuenta. Verifica los datos.'));
      } else {
        setError(extractErrorMessage(err, 'Correo o contraseña incorrectos.'));
      }
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <div className="min-h-screen bg-slate-50 flex items-center justify-center p-6 font-sans">
      <div className="w-full max-w-md bg-white rounded-2xl border border-slate-200 shadow-sm p-8 space-y-6">
        <div className="flex flex-col items-center text-center">
          <div className="w-12 h-12 rounded-xl bg-emerald-50 border border-emerald-200 flex items-center justify-center mb-3">
            <Shield className="w-6 h-6 text-emerald-600" />
          </div>
          <h1 className="text-xl font-semibold text-slate-900">Autorregulador de Ocio</h1>
          <p className="text-xs text-slate-500 mt-1">
            Acompañamiento digital y billetera de tiempo para el hogar
          </p>
        </div>

        <div className="flex rounded-lg border border-slate-200 p-1 bg-slate-50">
          <button
            type="button"
            onClick={() => { setMode('login'); setError(''); }}
            className={`flex-1 py-2 text-xs font-semibold rounded-md transition-colors cursor-pointer ${
              mode === 'login' ? 'bg-white text-slate-900 shadow-sm' : 'text-slate-500 hover:text-slate-700'
            }`}
          >
            Iniciar sesión
          </button>
          <button
            type="button"
            onClick={() => { setMode('register'); setError(''); }}
            className={`flex-1 py-2 text-xs font-semibold rounded-md transition-colors cursor-pointer ${
              mode === 'register' ? 'bg-white text-slate-900 shadow-sm' : 'text-slate-500 hover:text-slate-700'
            }`}
          >
            Crear cuenta
          </button>
        </div>

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label className="block text-xs font-medium text-slate-700 mb-1">Correo electrónico</label>
            <div className="relative">
              <Mail className="w-4 h-4 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
              <input
                type="email"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                className="w-full pl-9 pr-3.5 py-2 text-sm border border-slate-300 rounded-lg"
                placeholder="tutor@correo.com"
                autoComplete="email"
                required
                maxLength={200}
              />
            </div>
          </div>

          <div>
            <label className="block text-xs font-medium text-slate-700 mb-1">Contraseña</label>
            <div className="relative">
              <Lock className="w-4 h-4 text-slate-400 absolute left-3 top-1/2 -translate-y-1/2" />
              <input
                type="password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                className="w-full pl-9 pr-3.5 py-2 text-sm border border-slate-300 rounded-lg"
                placeholder="••••••••"
                autoComplete={mode === 'register' ? 'new-password' : 'current-password'}
                required
                minLength={mode === 'register' ? 6 : 1}
              />
            </div>
            {mode === 'register' && (
              <p className="mt-1 text-[11px] text-slate-400">
                Mínimo 6 caracteres. Al crear la cuenta ingresarás directamente como Tutor.
              </p>
            )}
          </div>

          {error && <p className="text-xs text-rose-600 font-medium">{error}</p>}

          <button
            type="submit"
            disabled={isLoading}
            className="w-full inline-flex items-center justify-center gap-2 py-2.5 bg-slate-900 hover:bg-slate-800 text-white text-sm font-semibold rounded-lg cursor-pointer disabled:opacity-60"
          >
            {mode === 'register' ? <UserPlus className="w-4 h-4" /> : <LogIn className="w-4 h-4" />}
            <span>
              {isLoading
                ? 'Procesando...'
                : mode === 'register'
                  ? 'Crear cuenta e ingresar'
                  : 'Iniciar sesión'}
            </span>
          </button>
        </form>

        <div className="relative">
          <div className="absolute inset-0 flex items-center">
            <div className="w-full border-t border-slate-200" />
          </div>
          <div className="relative flex justify-center">
            <span className="bg-white px-3 text-xs text-slate-400">o continúa con</span>
          </div>
        </div>

        <div className="space-y-2">
          <div ref={googleButtonRef} className="flex justify-center min-h-[44px]" />
          {!googleReady && (
            <p className="text-[11px] text-slate-400 text-center">
              El botón de Google aparece si el origen está autorizado en Google Cloud Console.
            </p>
          )}
        </div>
      </div>
    </div>
  );
}
