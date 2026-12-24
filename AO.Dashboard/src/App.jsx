import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import LoginPage from './pages/LoginPage';
import DashboardPage from './pages/DashboardPage';
import DeviceDetailPage from './pages/DeviceDetailPage';
import PoliciesPage from './pages/PoliciesPage';
import GrayZonePage from './pages/GrayZonePage';
import { authService } from './services/authService';

function ProtectedRoute({ children, requireTutor = false }) {
  const user = authService.getCurrentUser();
  if (!authService.isAuthenticated() || !user) {
    return <Navigate to="/login" replace />;
  }
  if (requireTutor && user.role !== 'Tutor') {
    return <Navigate to="/" replace />;
  }
  return children;
}

function PublicOnlyRoute({ children }) {
  if (authService.isAuthenticated()) {
    return <Navigate to="/" replace />;
  }
  return children;
}

export default function App() {
  return (
    <BrowserRouter>
      <Routes>
        <Route
          path="/login"
          element={
            <PublicOnlyRoute>
              <LoginPage />
            </PublicOnlyRoute>
          }
        />
        <Route
          path="/"
          element={
            <ProtectedRoute>
              <DashboardPage />
            </ProtectedRoute>
          }
        />
        <Route
          path="/device/:mac"
          element={
            <ProtectedRoute>
              <DeviceDetailPage />
            </ProtectedRoute>
          }
        />
        <Route
          path="/policies"
          element={
            <ProtectedRoute requireTutor>
              <PoliciesPage />
            </ProtectedRoute>
          }
        />
        <Route
          path="/grayzone"
          element={
            <ProtectedRoute requireTutor>
              <GrayZonePage />
            </ProtectedRoute>
          }
        />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </BrowserRouter>
  );
}
