import { useEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { Shield, LayoutDashboard, Sliders, Inbox, LogOut, User, ChevronDown, Users, Mail, ShieldCheck, Copy, Trash2, UserPlus } from 'lucide-react';
import { authService } from '../../services/authService';
import { useAuth } from '../../context/authContext';
import { familyService } from '../../services/familyService';
import api from '../../services/api';

export default function Navbar() {
  const location = useLocation();
  const navigate = useNavigate();
  const { logout } = useAuth();
  const user = authService.getCurrentUser();
  const isTutor = user?.role === 'Tutor';

  const [open, setOpen] = useState(false);
  const [tab, setTab] = useState('perfil');
  const [me, setMe] = useState(null);
  const [family, setFamily] = useState(null);
  const [invite, setInvite] = useState(null);
  const [busy, setBusy] = useState(false);
  const [msg, setMsg] = useState('');
  const menuRef = useRef(null);

  const handleLogout = () => {
    logout();
    navigate('/login');
  };

  useEffect(() => {
    function onDocClick(e) {
      if (menuRef.current && !menuRef.current.contains(e.target)) setOpen(false);
    }
    document.addEventListener('mousedown', onDocClick);
    return () => document.removeEventListener('mousedown', onDocClick);
  }, []);

  const loadData = async () => {
    try {
      const [meRes, fam] = await Promise.all([
        api.get('/auth/me').then((r) => r.data).catch(() => null),
        familyService.getMe().catch(() => null)
      ]);
      if (meRes) setMe(meRes);
      if (fam) setFamily(fam);
    } catch {
      // no-op
    }
  };

  const toggleMenu = async () => {
    const next = !open;
    setOpen(next);
    setMsg('');
    setInvite(null);
    if (next) {
      setTab('perfil');
      await loadData();
    }
  };

  const handleCreateInvite = async () => {
    setBusy(true);
    setMsg('');
    try {
      const data = await familyService.createInvite();
      setInvite(data);
    } catch (err) {
      setMsg(err?.response?.data?.message || 'No se pudo generar el código.');
    } finally {
      setBusy(false);
    }
  };

  const handleRemove = async (memberId) => {
    if (!window.confirm('¿Quitar este tutor del hogar?')) return;
    setBusy(true);
    setMsg('');
    try {
      await familyService.removeMember(memberId);
      await loadData();
    } catch (err) {
      setMsg(err?.response?.data?.message || 'No se pudo quitar el tutor.');
    } finally {
      setBusy(false);
    }
  };

  const copyCode = async () => {
    if (!invite?.code) return;
    try {
      await navigator.clipboard.writeText(invite.code);
      setMsg('Código copiado.');
    } catch {
      setMsg('No se pudo copiar automáticamente.');
    }
  };

  const navLinkClass = (path) =>
    `inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-sm font-medium transition-colors ${
      location.pathname === path
        ? 'bg-slate-900 text-white'
        : 'text-slate-600 hover:bg-slate-100 hover:text-slate-900'
    }`;

  const displayName = me?.displayName || user?.displayName || user?.username || 'Sesión';
  const email = me?.email || me?.username || user?.username || '';
  const familyRole = me?.familyRole || family?.familyRole;
  const familyName = me?.familyName || family?.familyName;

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
          <div className="relative" ref={menuRef}>
            <button
              type="button"
              onClick={toggleMenu}
              className={`inline-flex items-center gap-1.5 px-3 py-1 rounded-full text-xs font-semibold border cursor-pointer ${
                isTutor
                  ? 'bg-amber-50 text-amber-800 border-amber-200 hover:bg-amber-100'
                  : 'bg-blue-50 text-blue-800 border-blue-200 hover:bg-blue-100'
              }`}
              title={displayName}
            >
              <User className="w-3.5 h-3.5" />
              <span>{displayName}</span>
              <ChevronDown className="w-3.5 h-3.5" />
            </button>

            {open && (
              <div className="absolute right-0 mt-2 w-80 bg-white border border-slate-200 rounded-xl shadow-lg p-3 z-30">
                <div className="flex gap-1 mb-3 border-b border-slate-100 pb-2">
                  <button
                    type="button"
                    onClick={() => setTab('perfil')}
                    className={`px-3 py-1.5 text-xs font-semibold rounded-md cursor-pointer ${tab === 'perfil' ? 'bg-slate-900 text-white' : 'text-slate-600 hover:bg-slate-100'}`}
                  >
                    Perfil
                  </button>
                  <button
                    type="button"
                    onClick={() => setTab('tutores')}
                    className={`px-3 py-1.5 text-xs font-semibold rounded-md cursor-pointer ${tab === 'tutores' ? 'bg-slate-900 text-white' : 'text-slate-600 hover:bg-slate-100'}`}
                  >
                    Tutores
                  </button>
                </div>

                {tab === 'perfil' && (
                  <div className="space-y-2 text-xs text-slate-700">
                    <div className="font-semibold text-slate-900 text-sm">{displayName}</div>
                    <div className="flex items-center gap-2 text-slate-600"><Mail className="w-3.5 h-3.5" /><span className="break-all">{email}</span></div>
                    <div className="flex items-center gap-2 text-slate-600"><ShieldCheck className="w-3.5 h-3.5" /><span>Rol: {user?.role || 'Tutor'}</span></div>
                    <div className="flex items-center gap-2 text-slate-600"><Users className="w-3.5 h-3.5" /><span>Hogar: {familyName || 'Sin familia'}</span></div>
                    {familyRole && <div className="text-slate-500">Rol en hogar: {familyRole === 'AdminTutor' ? 'Administrador' : 'Co-Tutor'}</div>}
                  </div>
                )}

                {tab === 'tutores' && (
                  <div className="space-y-3">
                    {!family?.hasFamily ? (
                      <p className="text-xs text-slate-500">Aún no perteneces a un hogar. Vincula una PC para crear uno o usa "Unirse".</p>
                    ) : (
                      <>
                        <div className="space-y-1.5">
                          {(family.members || []).map((m) => (
                            <div key={m.id} className="flex items-center justify-between gap-2 text-xs border border-slate-100 rounded-lg px-2.5 py-2">
                              <div className="min-w-0">
                                <div className="font-medium text-slate-800 truncate">{m.displayName || m.username}{m.isCurrentUser ? ' (tú)' : ''}</div>
                                <div className="text-slate-500 truncate">{m.email || m.username} · {m.familyRole === 'AdminTutor' ? 'Administrador' : 'Co-Tutor'}</div>
                              </div>
                              {family.canManageMembers && !m.isCurrentUser && (
                                <button
                                  type="button"
                                  disabled={busy}
                                  onClick={() => handleRemove(m.id)}
                                  className="p-1.5 text-rose-600 hover:bg-rose-50 rounded cursor-pointer disabled:opacity-50"
                                  title="Quitar tutor"
                                >
                                  <Trash2 className="w-3.5 h-3.5" />
                                </button>
                              )}
                            </div>
                          ))}
                        </div>

                        {family.canManageMembers && (
                          <div className="border-t border-slate-100 pt-2 space-y-2">
                            <button
                              type="button"
                              disabled={busy}
                              onClick={handleCreateInvite}
                              className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-slate-900 hover:bg-slate-800 text-white text-xs font-semibold rounded-lg cursor-pointer disabled:opacity-50"
                            >
                              <UserPlus className="w-3.5 h-3.5" />
                              <span>Generar código de invitación</span>
                            </button>
                            {invite?.code && (
                              <div className="bg-slate-50 border border-slate-200 rounded-lg p-2.5">
                                <div className="text-[11px] text-slate-500 mb-1">Comparte este código (expira en 15 min):</div>
                                <div className="flex items-center gap-2">
                                  <div className="font-mono text-lg font-bold tracking-widest text-slate-900">{invite.code}</div>
                                  <button type="button" onClick={copyCode} className="p-1.5 text-slate-500 hover:bg-slate-200 rounded cursor-pointer" title="Copiar">
                                    <Copy className="w-3.5 h-3.5" />
                                  </button>
                                </div>
                              </div>
                            )}
                          </div>
                        )}

                        {!family.canManageMembers && (
                          <p className="text-[11px] text-slate-400">Solo el tutor administrador puede agregar o quitar tutores.</p>
                        )}
                      </>
                    )}
                    {msg && <p className="text-[11px] text-slate-600">{msg}</p>}
                  </div>
                )}
              </div>
            )}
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
