import { useState, useEffect } from 'react';
import { Wallet, Unlock, Save, AlertTriangle } from 'lucide-react';
import Card from '../dashboard/Card';
import { walletService } from '../../services/walletService';

const formatSeconds = (seconds) => {
  if (seconds === undefined || seconds === null) return '00:00';
  const sign = seconds < 0 ? '-' : '';
  const abs = Math.abs(Math.round(seconds));
  const hrs = Math.floor(abs / 3600);
  const mins = Math.floor((abs % 3600) / 60);
  const secs = abs % 60;
  return hrs > 0
    ? `${sign}${String(hrs).padStart(2, '0')}:${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`
    : `${sign}${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
};

const STATUS_LABELS = {
  0: { label: 'Sin actividad', badge: 'bg-slate-100 text-slate-700 border-slate-200' },
  1: { label: 'Sumando tiempo de estudio', badge: 'bg-emerald-50 text-emerald-700 border-emerald-200' },
  2: { label: 'En pausa (Uso neutro)', badge: 'bg-amber-50 text-amber-700 border-amber-200' },
  3: { label: 'Usando tiempo libre', badge: 'bg-blue-50 text-blue-700 border-blue-200' },
  4: { label: 'Poco tiempo restante', badge: 'bg-orange-50 text-orange-700 border-orange-200' },
  5: { label: 'Usando tiempo prestado', badge: 'bg-rose-50 text-rose-700 border-rose-200' },
  6: { label: 'Tiempo agotado', badge: 'bg-red-100 text-red-800 border-red-300' },
  InactiveAfk: { label: 'Sin actividad', badge: 'bg-slate-100 text-slate-700 border-slate-200' },
  Accumulating: { label: 'Sumando tiempo de estudio', badge: 'bg-emerald-50 text-emerald-700 border-emerald-200' },
  Neutral: { label: 'En pausa (Uso neutro)', badge: 'bg-amber-50 text-amber-700 border-amber-200' },
  Consuming: { label: 'Usando tiempo libre', badge: 'bg-blue-50 text-blue-700 border-blue-200' },
  GraceAlert: { label: 'Poco tiempo restante', badge: 'bg-orange-50 text-orange-700 border-orange-200' },
  OverdraftDebt: { label: 'Usando tiempo prestado', badge: 'bg-rose-50 text-rose-700 border-rose-200' },
  Blocked: { label: 'Tiempo agotado', badge: 'bg-red-100 text-red-800 border-red-300' }
};

export default function WalletStatusPanel({ macAddress, walletState, isTutor, onWalletUpdated }) {
  const [rateR, setRateR] = useState(0.5);
  const [penaltyP, setPenaltyP] = useState(2.0);
  const [maxOverdraftMin, setMaxOverdraftMin] = useState(10);
  const [defaultDailyMinutes, setDefaultDailyMinutes] = useState(20);
  const [keepAccumulated, setKeepAccumulated] = useState(false);
  const [overdraftEnabled, setOverdraftEnabled] = useState(true);
  const [feedback, setFeedback] = useState('');
  const [isSaving, setIsSaving] = useState(false);

  useEffect(() => {
    if (walletState) {
      setRateR(walletState.conversionRateR ?? 0.5);
      setPenaltyP(walletState.penaltyFactorP ?? 2.0);
      setMaxOverdraftMin(Math.round((walletState.maxOverdraftSeconds ?? 600) / 60));
      setDefaultDailyMinutes(walletState.defaultDailyMinutes ?? 20);
      setKeepAccumulated(Boolean(walletState.keepAccumulatedTimeAcrossDays));
      setOverdraftEnabled(walletState.isOverdraftEnabledByTutor ?? true);
    }
  }, [walletState]);

  const balance = walletState?.balanceSeconds ?? 0;
  const isNegative = balance < 0;
  const statusInfo = STATUS_LABELS[walletState?.status] || STATUS_LABELS.Neutral;

  const handleSaveParams = async (e) => {
    e.preventDefault();
    if (!macAddress) return;

    const parsedDaily = Number(defaultDailyMinutes);
    if (!Number.isInteger(parsedDaily) || parsedDaily < 1) {
      setFeedback('El tiempo inicial diario debe ser un número entero positivo (mínimo 1 minuto).');
      return;
    }

    setIsSaving(true);
    setFeedback('');
    try {
      await walletService.updateParameters(macAddress, {
        conversionRateR: Number(rateR),
        penaltyFactorP: Number(penaltyP),
        maxOverdraftSeconds: Number(maxOverdraftMin) * 60,
        isOverdraftEnabledByTutor: Boolean(overdraftEnabled),
        defaultDailyMinutes: parsedDaily,
        keepAccumulatedTimeAcrossDays: Boolean(keepAccumulated)
      });
      setFeedback('Reglas de tiempo actualizadas en la computadora.');
      if (onWalletUpdated) onWalletUpdated();
    } catch {
      setFeedback('No se pudieron guardar los cambios en este momento.');
    } finally {
      setIsSaving(false);
    }
  };

  const handleForceUnlock = async (minutes) => {
    if (!macAddress) return;
    setIsSaving(true);
    setFeedback('');
    try {
      await walletService.forceUnlock(
        macAddress,
        minutes * 60,
        `Tiempo adicional otorgado por el Tutor (+${minutes} min)`
      );
      setFeedback(`Se enviaron +${minutes} minutos de tiempo libre al instante.`);
      if (onWalletUpdated) onWalletUpdated();
    } catch {
      setFeedback('No se pudo enviar el tiempo adicional.');
    } finally {
      setIsSaving(false);
    }
  };

  return (
    <Card
      title="Billetera de Tiempo"
      icon={Wallet}
      rightAction={isTutor ? 'Controles del Tutor' : 'Resumen de tu Tiempo'}
    >
      <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
        {/* Panel izquierdo: Saldo / Deuda y Estado actual */}
        <div className="flex flex-col justify-between p-4 rounded-xl bg-slate-50 border border-slate-200">
          <div className="flex items-center justify-between">
            <span className="text-xs font-semibold uppercase tracking-wider text-slate-500">
              {isNegative ? 'Tiempo por recuperar' : 'Tiempo libre disponible'}
            </span>
            <span className={`px-2.5 py-0.5 text-xs font-semibold rounded-full border ${statusInfo.badge}`}>
              {statusInfo.label}
            </span>
          </div>

          <div className="my-4">
            <span
              className={`text-4xl font-mono font-bold tracking-tight ${
                isNegative ? 'text-rose-600' : 'text-emerald-700'
              }`}
            >
              {formatSeconds(balance)}
            </span>
            {isNegative && (
              <p className="text-xs text-rose-600 mt-1 flex items-center gap-1">
                <AlertTriangle className="w-3.5 h-3.5 shrink-0" />
                <span>El tiempo de estudio recuperará primero estos minutos antes de volver a sumar saldo.</span>
              </p>
            )}
          </div>

          <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 pt-3 border-t border-slate-200 text-xs text-slate-600">
            <div>
              <span className="block text-slate-400">Tiempo diario</span>
              <span className="font-semibold text-slate-800">{defaultDailyMinutes} min</span>
            </div>
            <div>
              <span className="block text-slate-400">Recompensa</span>
              <span className="font-semibold text-slate-800">{Math.round(rateR * 60)}s por min</span>
            </div>
            <div>
              <span className="block text-slate-400">Costo préstamo</span>
              <span className="font-semibold text-slate-800">{penaltyP}x</span>
            </div>
            <div>
              <span className="block text-slate-400">Préstamo máx.</span>
              <span className="font-semibold text-slate-800">{maxOverdraftMin} min</span>
            </div>
          </div>
        </div>

        {/* Panel derecho: Controles del Tutor o guía para el Estudiante */}
        {isTutor ? (
          <form onSubmit={handleSaveParams} className="space-y-3">
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
              <div>
                <label className="block text-xs font-medium text-slate-600 mb-1">Tiempo inicial (min)</label>
                <input
                  type="number"
                  step="1"
                  min="1"
                  value={defaultDailyMinutes}
                  onChange={(e) => setDefaultDailyMinutes(e.target.value.replace(/[^\d]/g, ''))}
                  title="Minutos gratuitos que recibe al iniciar cada día (entero positivo)"
                  className="w-full px-2.5 py-1.5 text-sm border border-slate-300 rounded-lg"
                  required
                />
              </div>
              <div>
                <label className="block text-xs font-medium text-slate-600 mb-1">Recompensa estudio</label>
                <input
                  type="number"
                  step="0.1"
                  min="0.1"
                  max="2.0"
                  value={rateR}
                  onChange={(e) => setRateR(e.target.value)}
                  title="Ej: 0.5 otorga 30 segundos de ocio por cada minuto de estudio"
                  className="w-full px-2.5 py-1.5 text-sm border border-slate-300 rounded-lg"
                />
              </div>
              <div>
                <label className="block text-xs font-medium text-slate-600 mb-1">Costo de préstamo</label>
                <input
                  type="number"
                  step="0.5"
                  min="1.0"
                  max="5.0"
                  value={penaltyP}
                  onChange={(e) => setPenaltyP(e.target.value)}
                  title="Cuántas veces debe reponerse con estudio el tiempo prestado"
                  className="w-full px-2.5 py-1.5 text-sm border border-slate-300 rounded-lg"
                />
              </div>
              <div>
                <label className="block text-xs font-medium text-slate-600 mb-1">Tope préstamo (min)</label>
                <input
                  type="number"
                  min="0"
                  max="60"
                  value={maxOverdraftMin}
                  onChange={(e) => setMaxOverdraftMin(e.target.value)}
                  className="w-full px-2.5 py-1.5 text-sm border border-slate-300 rounded-lg"
                />
              </div>
            </div>

            <div className="space-y-2 pt-1">
              <div className="flex items-center justify-between gap-3 p-2.5 rounded-lg bg-slate-50 border border-slate-200">
                <div>
                  <span className="block text-xs font-medium text-slate-800">
                    Mantener tiempo acumulado entre días
                  </span>
                  <span className="block text-[11px] text-slate-500">
                    {keepAccumulated
                      ? 'Activado: los minutos sobrantes de hoy se suman al día siguiente.'
                      : 'Apagado: cada día inicia desde el tiempo inicial (cobrando deudas si existen).'}
                  </span>
                </div>
                <button
                  type="button"
                  role="switch"
                  aria-checked={keepAccumulated}
                  onClick={() => setKeepAccumulated((prev) => !prev)}
                  className={`relative inline-flex h-6 w-11 shrink-0 cursor-pointer rounded-full border-2 border-transparent transition-colors duration-200 ${
                    keepAccumulated ? 'bg-emerald-600' : 'bg-slate-300'
                  }`}
                >
                  <span
                    className={`pointer-events-none inline-block h-5 w-5 transform rounded-full bg-white shadow transition duration-200 ${
                      keepAccumulated ? 'translate-x-5' : 'translate-x-0'
                    }`}
                  />
                </button>
              </div>

              <label className="flex items-center gap-2 text-xs text-slate-700 cursor-pointer">
                <input
                  type="checkbox"
                  checked={overdraftEnabled}
                  onChange={(e) => setOverdraftEnabled(e.target.checked)}
                  className="rounded border-slate-300"
                />
                <span>Permitir pedir minutos extra para terminar una partida o video</span>
              </label>
            </div>

            <div className="flex flex-wrap items-center gap-2 pt-1">
              <button
                type="submit"
                disabled={isSaving}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-slate-900 hover:bg-slate-800 text-white text-xs font-semibold rounded-lg cursor-pointer"
              >
                <Save className="w-3.5 h-3.5" />
                <span>Guardar Cambios</span>
              </button>

              <button
                type="button"
                disabled={isSaving}
                onClick={() => handleForceUnlock(15)}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-emerald-600 hover:bg-emerald-700 text-white text-xs font-semibold rounded-lg cursor-pointer"
              >
                <Unlock className="w-3.5 h-3.5" />
                <span>Otorgar +15 min ahora</span>
              </button>
            </div>

            {feedback && <p className="text-xs text-emerald-700 font-medium">{feedback}</p>}
          </form>
        ) : (
          <div className="flex flex-col justify-center p-4 rounded-xl bg-blue-50/50 border border-blue-100 text-xs text-slate-700 space-y-2">
            <p className="font-semibold text-slate-900">¿Cómo funciona tu tiempo libre?</p>
            <p>• Cada día comienzas con <strong>{defaultDailyMinutes} minutos</strong> de tiempo libre (si quedó deuda pendiente, se descuenta de ahí).</p>
            <p>• Por cada minuto de estudio activo ganas <strong>{Math.round(rateR * 60)} segundos</strong> adicionales.</p>
            <p>• Las herramientas generales (como la calculadora o tus carpetas) no gastan tu saldo.</p>
            <p>• Si pides minutos prestados para terminar una partida, luego se recuperan estudiando (<strong>{penaltyP}x</strong>).</p>
          </div>
        )}
      </div>
    </Card>
  );
}
