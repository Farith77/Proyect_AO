import { useState, useEffect, useCallback } from 'react';
import { useParams, Link } from 'react-router-dom';
import { ArrowLeft, Activity, List, PieChart, TrendingUp } from 'lucide-react';
import Navbar from '../components/dashboard/Navbar';
import Card from '../components/dashboard/Card';
import ContextTimeline from '../components/dashboard/ContextTimeline';
import AppUsageChart from '../components/dashboard/AppUsageChart';
import WalletStatusPanel from '../components/wallet/WalletStatusPanel';
import WalletHistoryChart from '../components/wallet/WalletHistoryChart';
import { dashboardService } from '../services/dashboardService';
import { walletService } from '../services/walletService';
import { authService } from '../services/authService';
import DateFilter from '../components/dashboard/DateFilter';
import { useSelectedDate } from '../hooks/useSelectedDate';
import { useVisiblePolling } from '../hooks/useVisiblePolling';
import { formatFechaLarga } from '../utils/dateUtils';

const formatMinutes = (totalMinutes) => {
  if (!totalMinutes || totalMinutes === 0) return '0m';
  if (totalMinutes > 0 && totalMinutes < 1) return '< 1m';
  const hours = Math.floor(totalMinutes / 60);
  const minutes = Math.round(totalMinutes % 60);
  if (minutes === 60) return `${hours + 1}h 0m`;
  return hours > 0 ? `${hours}h ${minutes}m` : `${minutes}m`;
};

const APP_COLORS = {
  'Code.exe': '#517de3',
  'brave.exe': '#73a580',
  'chrome.exe': '#73a580',
  'idle.exe': '#e2e8f0',
  'explorer.exe': '#a57a4a',
  'SystemSettings.exe': '#64748b'
};

const CATEGORY_INFO = {
  WHITE: { label: 'Estudio', badge: 'bg-emerald-50 text-emerald-700 border-emerald-200' },
  YELLOW: { label: 'Neutro', badge: 'bg-amber-50 text-amber-700 border-amber-200' },
  BLACK: { label: 'Ocio', badge: 'bg-slate-800 text-white border-slate-900' },
  RED: { label: 'Bloqueado', badge: 'bg-rose-50 text-rose-700 border-rose-200' }
};

const getProcessColor = (processName) => {
  if (!processName) return '#a6a6a6';
  if (processName === 'Otros') return '#a6a6a6';

  const match = processName.match(/\(([^)]+)\)$/);
  const baseName = match ? match[1] : processName;

  if (APP_COLORS[baseName]) return APP_COLORS[baseName];
  let hash = 0;
  for (let i = 0; i < baseName.length; i++) hash = baseName.charCodeAt(i) + ((hash << 5) - hash);
  const c = (hash & 0x00ffffff).toString(16).toUpperCase();
  return '#' + '00000'.substring(0, 6 - c.length) + c;
};

const procesarDistribucion = (dist) => {
  if (!dist || dist.length === 0) return [];
  if (dist.length <= 8) return dist;

  const top7 = dist.slice(0, 7);
  const otros = dist.slice(7).reduce(
    (acc, curr) => {
      acc.percentage += curr.percentage || 0;
      return acc;
    },
    { processName: 'Otros', name: 'Otros', percentage: 0 }
  );

  otros.percentage = Math.round(otros.percentage * 10) / 10;
  return [...top7, otros];
};

export default function DeviceDetailPage() {
  const { mac } = useParams();
  const [role, setRole] = useState(() => authService.getCurrentUser()?.role || 'Tutor');
  const [resumen, setResumen] = useState(null);
  const [walletState, setWalletState] = useState(null);
  const [walletHistory, setWalletHistory] = useState([]);
  const [colorDist, setColorDist] = useState([]);
  const [registros, setRegistros] = useState([]);
  const [lineaTiempo, setLineaTiempo] = useState([]);
  const [distribucion, setDistribucion] = useState([]);
  const [isLoading, setIsLoading] = useState(true);

  const { selectedDate, setSelectedDate, isToday, search } = useSelectedDate();

  const fetchData = useCallback(
    async (showLoader = true) => {
      if (showLoader) setIsLoading(true);
      try {
        const [
          resumenData,
          walletData,
          walletHistoryData,
          coloresData,
          registrosData,
          lineaData,
          distribucionData
        ] = await Promise.all([
          dashboardService.getResumen(mac, selectedDate).catch(() => null),
          walletService.getWallet(mac).catch(() => null),
          dashboardService.getWalletHistory(mac, selectedDate).catch(() => []),
          dashboardService.getColores(mac, selectedDate).catch(() => []),
          dashboardService.getRegistros(mac, selectedDate).catch(() => []),
          dashboardService.getLineaTiempo(mac, selectedDate).catch(() => []),
          dashboardService.getDistribucion(mac, selectedDate).catch(() => [])
        ]);

        setResumen(resumenData);
        setWalletState(walletData?.state || null);
        setWalletHistory(walletHistoryData);
        setColorDist(
          (coloresData || []).map((c) => {
            const friendly = CATEGORY_INFO[c.color]?.label || c.color;
            return {
              name: `${friendly} (${c.timeSpentMinutes}m)`,
              percentage: c.percentage
            };
          })
        );
        setRegistros(registrosData);
        setDistribucion(procesarDistribucion(distribucionData));

        const formattedTimeline = lineaData.map((seg) => ({
          label: seg.label,
          percentage: seg.percentage,
          startTime: seg.startTime,
          color: getProcessColor(seg.processName)
        }));
        setLineaTiempo(formattedTimeline);
      } catch (error) {
        console.error('Error en la carga del dispositivo', error);
      } finally {
        if (showLoader) setIsLoading(false);
      }
    },
    [mac, selectedDate]
  );

  useEffect(() => {
    if (mac) fetchData(true);
  }, [mac, fetchData]);

  const refrescar = useCallback(() => fetchData(false), [fetchData]);
  useVisiblePolling(refrescar, 15000, Boolean(mac) && isToday);

  return (
    <div className="min-h-screen bg-slate-50 font-sans text-slate-800">
      <Navbar onRoleChange={setRole} />

      <div className="max-w-6xl mx-auto p-4 sm:p-8 space-y-6">
        <div className="flex flex-col gap-4 mb-2">
          <Link
            to={{ pathname: '/', search: search ? `?${search}` : '' }}
            className="inline-flex items-center text-sm text-slate-500 hover:text-blue-600 transition-colors w-fit"
          >
            <ArrowLeft className="w-4 h-4 mr-1" />
            Volver al resumen
          </Link>
          <div className="flex justify-between items-start">
            <div className="flex flex-col gap-1">
              <div className="flex items-baseline gap-3">
                <h1 className="text-2xl font-medium text-slate-900">Computadora</h1>
                <span className="text-lg text-slate-700 font-mono tracking-tight">{mac}</span>
              </div>
              <p className="text-sm text-slate-500">{formatFechaLarga(selectedDate)}</p>
            </div>
            <DateFilter value={selectedDate} onChange={setSelectedDate} />
          </div>
        </div>

        <WalletStatusPanel
          macAddress={mac}
          walletState={walletState}
          isTutor={role === 'Tutor'}
          onWalletUpdated={() => fetchData(false)}
        />

        <div className="grid grid-cols-2 md:grid-cols-4 gap-8 pb-2">
          <div className="flex flex-col">
            <span className="text-sm text-emerald-700 font-medium mb-1">Tiempo de Estudio</span>
            <span className="text-3xl font-medium text-slate-900">
              {isLoading ? '...' : formatMinutes(resumen?.whiteProductiveMinutes)}
            </span>
          </div>
          <div className="flex flex-col">
            <span className="text-sm text-slate-700 font-medium mb-1">Tiempo de Ocio</span>
            <span className="text-3xl font-medium text-slate-900">
              {isLoading ? '...' : formatMinutes(resumen?.blackLeisureMinutes)}
            </span>
          </div>
          <div className="flex flex-col">
            <span className="text-sm text-amber-700 font-medium mb-1">Uso Neutro</span>
            <span className="text-3xl font-medium text-slate-900">
              {isLoading ? '...' : formatMinutes(resumen?.yellowNeutralMinutes)}
            </span>
          </div>
          <div className="flex flex-col">
            <span className="text-sm text-slate-700 mb-1">Sin Actividad</span>
            <span className="text-3xl font-medium text-slate-900">
              {isLoading ? '...' : formatMinutes(resumen?.totalIdleMinutes)}
            </span>
          </div>
        </div>

        <Card title="Evolución del Saldo Durante el Día" icon={TrendingUp}>
          <WalletHistoryChart data={walletHistory} />
        </Card>

        <Card title="Línea de Tiempo de Uso" icon={Activity}>
          <div className="mt-4">
            {lineaTiempo.length > 0 ? (
              <ContextTimeline
                segments={lineaTiempo}
                firstTime={resumen?.firstRecordTime}
                lastTime={resumen?.lastRecordTime}
              />
            ) : isLoading ? (
              <div className="h-6 w-full bg-slate-100 rounded animate-pulse"></div>
            ) : (
              <div className="h-6 flex items-center justify-center text-slate-400 text-sm">
                Sin actividad registrada en esta fecha
              </div>
            )}
          </div>
        </Card>

        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
          <Card title="Programas más usados" icon={PieChart}>
            {distribucion.length > 0 ? (
              <AppUsageChart data={distribucion} centerText={formatMinutes(resumen?.totalActiveMinutes)} />
            ) : (
              <div className="h-48 flex items-center justify-center text-slate-400 text-sm">
                Sin actividad suficiente
              </div>
            )}
          </Card>

          <Card title="Proporción entre Estudio y Ocio" icon={PieChart}>
            {colorDist.length > 0 ? (
              <AppUsageChart data={colorDist} centerText="Resumen" />
            ) : (
              <div className="h-48 flex items-center justify-center text-slate-400 text-sm">
                Sin actividad suficiente
              </div>
            )}
          </Card>
        </div>

        <Card title="Historial Reciente de Actividad" icon={List}>
          <div className="overflow-x-auto w-full mt-2">
            <table className="w-full text-sm text-left whitespace-nowrap">
              <thead className="text-slate-500 border-b border-slate-200">
                <tr>
                  <th className="pb-3 pr-4 font-medium">Hora</th>
                  <th className="pb-3 px-4 font-medium">Categoría</th>
                  <th className="pb-3 px-4 font-medium">Programa</th>
                  <th className="pb-3 px-4 font-medium w-full">Actividad / Ventana</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {registros.map((log, i) => {
                  const colorKey = (log.color || 'YELLOW').toUpperCase();
                  const cat = CATEGORY_INFO[colorKey] || CATEGORY_INFO.YELLOW;
                  return (
                    <tr key={i} className="text-slate-800 hover:bg-slate-50/50 transition-colors">
                      <td className="py-3 pr-4 font-mono text-xs text-slate-400 font-medium">{log.time}</td>
                      <td className="py-3 px-4">
                        <span className={`px-2.5 py-0.5 text-xs font-semibold rounded-full border ${cat.badge}`}>
                          {cat.label}
                        </span>
                      </td>
                      <td className="py-3 px-4 font-semibold text-slate-800">{log.process}</td>
                      <td
                        className="py-3 px-4 text-slate-600 font-medium truncate max-w-xs md:max-w-md"
                        title={log.window}
                      >
                        {log.window}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </Card>
      </div>
    </div>
  );
}
