import { Link, useLocation } from 'react-router-dom';

const formatWalletBalance = (seconds) => {
  if (seconds === undefined || seconds === null) return '00:00';
  const sign = seconds < 0 ? '-' : '';
  const abs = Math.abs(Math.round(seconds));
  const mins = Math.floor(abs / 60);
  const secs = abs % 60;
  return `${sign}${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
};

const FRIENDLY_STATUS = {
  InactiveAfk: 'Sin actividad',
  Accumulating: 'Sumando estudio',
  Neutral: 'En uso neutro',
  Consuming: 'Usando tiempo libre',
  GraceAlert: 'Poco tiempo restante',
  OverdraftDebt: 'Tiempo prestado',
  Blocked: 'Tiempo agotado'
};

export default function DeviceTable({ devices }) {
  const location = useLocation();
  if (!devices || devices.length === 0) {
    return <div className="p-8 text-center text-sm text-slate-500">Aún no hay computadoras conectadas.</div>;
  }

  return (
    <div className="overflow-x-auto w-full mt-4">
      <table className="w-full text-sm text-left">
        <thead className="text-slate-600 border-b border-slate-200">
          <tr>
            <th className="pb-3 font-medium">Equipo</th>
            <th className="pb-3 font-medium">Estudiante</th>
            <th className="pb-3 font-medium">Tiempo de Estudio</th>
            <th className="pb-3 font-medium">Tiempo de Ocio</th>
            <th className="pb-3 font-medium">Saldo Disponible</th>
            <th className="pb-3 font-medium">Estado Actual</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-100">
          {devices.map((dev, i) => {
            const balanceSec = dev.walletBalanceSeconds ?? 0;
            const isDebt = balanceSec < 0;
            const statusText = FRIENDLY_STATUS[dev.walletStatus] || dev.status || 'Sin actividad';

            return (
              <tr key={i} className="text-slate-800 hover:bg-slate-50/70 transition-colors">
                <td className="py-4 font-mono text-xs text-slate-600">
                  <Link
                    to={{ pathname: `/device/${dev.mac}`, search: location.search }}
                    className="text-blue-600 font-semibold hover:underline"
                  >
                    {dev.mac}
                  </Link>
                </td>
                <td className={`py-4 ${dev.user === 'Por asignar' ? 'text-slate-400' : 'text-slate-900 font-medium'}`}>
                  {dev.user}
                </td>
                <td className="py-4 text-emerald-700 font-medium">{dev.whiteActivity || '0m'}</td>
                <td className="py-4 text-slate-700 font-medium">{dev.blackActivity || '0m'}</td>
                <td className="py-4">
                  <span
                    className={`inline-flex items-center px-2.5 py-0.5 rounded-full text-xs font-mono font-semibold ${
                      isDebt
                        ? 'bg-red-50 text-red-700 border border-red-200'
                        : 'bg-emerald-50 text-emerald-700 border border-emerald-200'
                    }`}
                  >
                    {formatWalletBalance(balanceSec)}
                  </span>
                </td>
                <td className={`py-4 ${dev.status === 'Activo' ? 'text-emerald-600 font-medium' : 'text-slate-500'}`}>
                  {statusText}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
