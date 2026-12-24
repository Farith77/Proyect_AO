import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import LoginPage from './pages/LoginPage';
import DashboardPage from './pages/DashboardPage';
import DeviceDetailPage from './pages/DeviceDetailPage';
import PoliciesPage from './pages/PoliciesPage';
import GrayZonePage from './pages/GrayZonePage';
import { AuthProvider } from './context/AuthProvider';
import { useAuth } from './context/authContext';
import { authService } from './services/authService';

function ProtectedRoute({ children, requireTutor = false }) {
  const { status } = useAuth();
  if (status === 'checking') {
    return <div className="min-h-screen flex items-center justify-center text-sm text-slate-500">Verificando sesión...</div>;
  }
  if (status !== 'authenticated') {
    return <Navigate to="/login" replace />;
  }
  const user = authService.getCurrentUser();
  if (requireTutor && user?.role !== 'Tutor') {
    return <Navigate to="/" replace />;
  }
  return children;
}

function PublicOnlyRoute({ children }) {
  const { status } = useAuth();
  if (status === 'checking') {
    return <div className="min-h-screen flex items-center justify-center text-sm text-slate-500">Verificando sesión...</div>;
  }
  if (status === 'authenticated') {
    return <Navigate to="/" replace />;
  }
  return children;
}

export default function App() {
  return (
    <AuthProvider>
      <BrowserRouter>
        <Routes>
          <Route
            path="/login"
            element={<PublicOnlyRoute><LoginPage /></PublicOnlyRoute>}
          />
          <Route
            path="/"
            element={<ProtectedRoute><DashboardPage /></ProtectedRoute>}
          />
          <Route
            path="/device/:mac"
            element={<ProtectedRoute><DeviceDetailPage /></ProtectedRoute>}
          />
          <Route
            path="/policies"
            element={<ProtectedRoute requireTutor><PoliciesPage /></ProtectedRoute>}
          />
          <Route
            path="/grayzone"
            element={<ProtectedRoute requireTutor><GrayZonePage /></ProtectedRoute>}
          />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </BrowserRouter>
    </AuthProvider>
  );
}
