import { useState, useEffect } from 'react';
import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import LoginPage from './pages/LoginPage';
import DashboardPage from './pages/DashboardPage';
import DeviceDetailPage from './pages/DeviceDetailPage';
import PoliciesPage from './pages/PoliciesPage';
import GrayZonePage from './pages/GrayZonePage';
import { authService } from './services/authService';
import api from './services/api';

function useSessionStatus() {
  const [status, setStatus] = useState(() =>
    authService.isAuthenticated() ? 'checking' : 'anonymous'
  );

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

  return status;
}

function ProtectedRoute({ children, sessionStatus, requireTutor = false }) {
  if (sessionStatus === 'checking') {
    return <div className="min-h-screen flex items-center justify-center text-sm text-slate-500">Verificando sesión...</div>;
  }
  if (sessionStatus !== 'authenticated') {
    return <Navigate to="/login" replace />;
  }
  const user = authService.getCurrentUser();
  if (requireTutor && user?.role !== 'Tutor') {
    return <Navigate to="/" replace />;
  }
  return children;
}

function PublicOnlyRoute({ children, sessionStatus }) {
  if (sessionStatus === 'checking') {
    return <div className="min-h-screen flex items-center justify-center text-sm text-slate-500">Verificando sesión...</div>;
  }
  if (sessionStatus === 'authenticated') {
    return <Navigate to="/" replace />;
  }
  return children;
}

export default function App() {
  const sessionStatus = useSessionStatus();

  return (
    <BrowserRouter>
      <Routes>
        <Route
          path="/login"
          element={<PublicOnlyRoute sessionStatus={sessionStatus}><LoginPage /></PublicOnlyRoute>}
        />
        <Route
          path="/"
          element={<ProtectedRoute sessionStatus={sessionStatus}><DashboardPage /></ProtectedRoute>}
        />
        <Route
          path="/device/:mac"
          element={<ProtectedRoute sessionStatus={sessionStatus}><DeviceDetailPage /></ProtectedRoute>}
        />
        <Route
          path="/policies"
          element={<ProtectedRoute sessionStatus={sessionStatus} requireTutor><PoliciesPage /></ProtectedRoute>}
        />
        <Route
          path="/grayzone"
          element={<ProtectedRoute sessionStatus={sessionStatus} requireTutor><GrayZonePage /></ProtectedRoute>}
        />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </BrowserRouter>
  );
}
