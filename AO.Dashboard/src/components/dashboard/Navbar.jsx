import { Link, useLocation, useNavigate } from 'react-router-dom';
import { Shield, LayoutDashboard, Sliders, Inbox, LogOut, User } from 'lucide-react';
import { authService } from '../../services/authService';
import { useAuth } from '../../context/authContext';

export default function Navbar() {
  const location = useLocation();
  const navigate = useNavigate();
  const { logout } = useAuth();
  const user = authService.getCurrentUser();
  const isTutor = user?.role === 'Tutor';

  const handleLogout = () => {
    logout();
    navigate('/login');
  };

  const navLinkClass = (path) =>
    `inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-sm font-medium transition-colors ${
      location.pathname === path
        ? 'bg-slate-900 text-white'
        : 'text-slate-600 hover:bg-slate-100 hover:text-slate-900'
    }`;

  return (
    <header className="bg-white border-b border-slate-200 sticky top-0 z-20">
      <div className="max-w-6xl mx-auto px-4 sm:px-6 py-2.5 flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-wrap items-center gap-3 sm:gap-6">
          <Link to="/" className="flex items-center gap-2 text-slate-900 font-semibold text-base">
            <Shield className="w-5 h-5 text-emerald-600 shrink-0" />
            <span>Autorregulador de Ocio</span>
          </Link>

          <nav className="flex flex-wrap items-center gap-1">
            <Link to="/" className={navLinkClass('/')}>
              <LayoutDashboard className="w-4 h-4" />
              <span>Resumen</span>
            </Link>

            {isTutor && (
              <>
                <Link to="/policies" className={navLinkClass('/policies')}>
                  <Sliders className="w-4 h-4" />
                  <span>Reglas y Palabras Clave</span>
                </Link>
                <Link to="/grayzone" className={navLinkClass('/grayzone')}>
                  <Inbox className="w-4 h-4" />
                  <span>Por Clasificar</span>
                </Link>
              </>
            )}
          </nav>
        </div>

        <div className="flex items-center gap-3">
          <div
            className={`inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-semibold border ${
              isTutor
                ? 'bg-amber-50 text-amber-800 border-amber-200'
                : 'bg-blue-50 text-blue-800 border-blue-200'
            }`}
            title={user?.displayName || user?.username || 'Usuario'}
          >
            <User className="w-3.5 h-3.5" />
            <span>{user?.displayName || user?.username || 'Sesión'}</span>
          </div>

          <button
            onClick={handleLogout}
            className="inline-flex items-center gap-1 text-xs text-slate-500 hover:text-slate-800 px-2 py-1 rounded cursor-pointer"
          >
            <LogOut className="w-3.5 h-3.5" />
            <span>Salir</span>
          </button>
        </div>
      </div>
    </header>
  );
}
