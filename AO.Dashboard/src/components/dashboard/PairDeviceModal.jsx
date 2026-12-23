import { useState } from 'react';
import { X, Link2, CheckCircle2, AlertCircle } from 'lucide-react';
import { dashboardService } from '../../services/dashboardService';

export default function PairDeviceModal({ isOpen, onClose, onPaired }) {
  const [code, setCode] = useState('');
  const [studentProfile, setStudentProfile] = useState('');
  const [error, setError] = useState('');
  const [success, setSuccess] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);

  if (!isOpen) return null;

  const formatCodeInput = (value) => {
    const cleaned = value.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 6);
    if (cleaned.length > 4) {
      return `${cleaned.slice(0, 4)}-${cleaned.slice(4)}`;
    }
    return cleaned;
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    setError('');
    setSuccess('');

    if (code.replace(/[^A-Z0-9]/g, '').length !== 6) {
      setError('Ingresa los 6 caracteres del código mostrado en la computadora (ej. A7K9-M2).');
      return;
    }

    if (!studentProfile.trim()) {
      setError('Escribe el nombre del estudiante o perfil para esta computadora.');
      return;
    }

    setIsSubmitting(true);
    try {
      const res = await dashboardService.approveDevicePairing(code.trim(), studentProfile.trim());
      setSuccess(`¡Listo! Equipo vinculado a "${res.rolAsignado || studentProfile.trim()}".`);
      if (onPaired) onPaired(res);
      setTimeout(() => {
        setCode('');
        setStudentProfile('');
        setSuccess('');
        onClose();
      }, 1100);
    } catch (err) {
      const msg = err?.response?.data?.message || 'No se pudo vincular el equipo. Verifica el código.';
      setError(msg);
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4">
      <div className="w-full max-w-md bg-white rounded-2xl border border-slate-200 shadow-xl p-6 space-y-5">
        <div className="flex items-start justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <div className="w-9 h-9 rounded-lg bg-emerald-50 border border-emerald-200 flex items-center justify-center">
              <Link2 className="w-4 h-4 text-emerald-700" />
            </div>
            <div>
              <h2 className="text-base font-semibold text-slate-900">Vincular PC</h2>
              <p className="text-xs text-slate-500">Ingresa el código que aparece en la computadora del estudiante</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="text-slate-400 hover:text-slate-700 p-1 rounded cursor-pointer"
            aria-label="Cerrar"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="space-y-4">
          <div>
            <label className="block text-xs font-medium text-slate-700 mb-1">
              Código de vinculación
            </label>
            <input
              type="text"
              value={code}
              onChange={(e) => setCode(formatCodeInput(e.target.value))}
              placeholder="A7K9-M2"
              className="w-full px-3.5 py-2.5 text-center font-mono text-2xl font-bold tracking-widest uppercase border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-emerald-500/30"
              autoFocus
              required
            />
          </div>

          <div>
            <label className="block text-xs font-medium text-slate-700 mb-1">
              Estudiante / Perfil asignado
            </label>
            <input
              type="text"
              value={studentProfile}
              onChange={(e) => setStudentProfile(e.target.value)}
              placeholder="Ej: Mateo - 5to Primaria"
              className="w-full px-3.5 py-2 text-sm border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-emerald-500/30"
              required
            />
          </div>

          {error && (
            <p className="text-xs text-rose-600 font-medium flex items-center gap-1.5">
              <AlertCircle className="w-4 h-4 shrink-0" />
              <span>{error}</span>
            </p>
          )}

          {success && (
            <p className="text-xs text-emerald-700 font-medium flex items-center gap-1.5">
              <CheckCircle2 className="w-4 h-4 shrink-0" />
              <span>{success}</span>
            </p>
          )}

          <div className="flex items-center justify-end gap-2 pt-1">
            <button
              type="button"
              onClick={onClose}
              className="px-3.5 py-2 text-xs font-medium text-slate-600 hover:bg-slate-100 rounded-lg cursor-pointer"
            >
              Cancelar
            </button>
            <button
              type="submit"
              disabled={isSubmitting}
              className="inline-flex items-center gap-1.5 px-4 py-2 bg-emerald-600 hover:bg-emerald-700 disabled:opacity-50 text-white text-xs font-semibold rounded-lg cursor-pointer"
            >
              <Link2 className="w-3.5 h-3.5" />
              <span>{isSubmitting ? 'Vinculando...' : 'Aprobar y Vincular'}</span>
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
