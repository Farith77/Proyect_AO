import { useState, useEffect, useCallback } from 'react';
import { PieChart, Clock, MonitorSmartphone, BookOpen, Gamepad2, ShieldAlert, Link2, Users } from 'lucide-react';
import Navbar from '../components/dashboard/Navbar';
import Card from '../components/dashboard/Card';
import DeviceTable from '../components/dashboard/DeviceTable';
import AppUsageChart from '../components/dashboard/AppUsageChart';
import PairDeviceModal from '../components/dashboard/PairDeviceModal';
import JoinFamilyModal from '../components/dashboard/JoinFamilyModal';
import { dashboardService } from '../services/dashboardService';
import { authService } from '../services/authService';
import { familyService } from '../services/familyService';
import DateFilter from '../components/dashboard/DateFilter';
import { useSelectedDate } from '../hooks/useSelectedDate';
import { useVisiblePolling } from '../hooks/useVisiblePolling';
import { formatFechaLarga } from '../utils/dateUtils';

const formatMinutes = (totalMinutes) => {
  if (!totalMinutes || totalMinutes === 0) return '0m';
  const hours = Math.floor(totalMinutes / 60);
  const minutes = Math.round(totalMinutes % 60);
  return hours > 0 ? `${hours}h ${minutes}m` : `${minutes}m`;
};

export default function DashboardPage() {
  const [role, setRole] = useState(() => authService.getCurrentUser()?.role || 'Tutor');
  const [deviceList, setDeviceList] = useState([]);
  const [globalMetrics, setGlobalMetrics] = useState({
    avgActivity: 0,
    totalWhiteMins: 0,
    totalYellowMins: 0,
    totalBlackMins: 0,
    totalRedBlocks: 0,
    execData: [],
    windowData: []
  });
  const [isLoading, setIsLoading] = useState(true);
  const [isPairModalOpen, setIsPairModalOpen] = useState(false);
  const [isJoinModalOpen, setIsJoinModalOpen] = useState(false);
  const [familyInfo, setFamilyInfo] = useState(null);

  const { selectedDate, setSelectedDate, isToday } = useSelectedDate();

  const fetchFamilyInfo = useCallback(async () => {
    try {
      const info = await familyService.getMe();
      setFamilyInfo(info);
    } catch {
      // no-op
    }
  }, []);

  useEffect(() => { fetchFamilyInfo(); }, [fetchFamilyInfo]);

  const fetchData = useCallback(async (showLoader = true) => {
    if (showLoader) setIsLoading(true);
    try {
      const devs = await dashboardService.getDispositivos();

      const statsPromises = devs.map(async (d) => {
        const resumen = await dashboardService.getResumen(d.macAddress, selectedDate).catch(() => null);
        const apps = await dashboardService.getDistribucion(d.macAddress, selectedDate).catch(() => []);
        const windows = await dashboardService.getDistribucionVentanas(d.macAddress, selectedDate).catch(() => []);
        return { mac: d.macAddress, user: d.rolAsignado || 'Estudiante', resumen, apps, windows };
      });
      const stats = await Promise.all(statsPromises);

      let sumActiveMins = 0;
      let sumWhiteMins = 0;
      let sumYellowMins = 0;
      let sumBlackMins = 0;
      let sumRedBlocks = 0;
      let activeDevicesCount = 0;

      const allApps = {};
      const allWindows = {};

      const tableData = stats.map((s) => {
        if (s.resumen) {
          if (s.resumen.totalActiveMinutes > 0) {
            activeDevicesCount++;
            sumActiveMins += s.resumen.totalActiveMinutes;
          }
          sumWhiteMins += s.resumen.whiteProductiveMinutes || 0;
          sumYellowMins += s.resumen.yellowNeutralMinutes || 0;
          sumBlackMins += s.resumen.blackLeisureMinutes || 0;
          sumRedBlocks += s.resumen.redBlockCount || 0;
        }

        s.apps.forEach((a) => (allApps[a.processName] = (allApps[a.processName] || 0) + a.timeSpentMinutes));
        s.windows.forEach((w) => (allWindows[w.processName] = (allWindows[w.processName] || 0) + w.timeSpentMinutes));

        return {
          mac: s.mac,
          user: s.user,
          whiteActivity: formatMinutes(s.resumen?.whiteProductiveMinutes || 0),
          blackActivity: formatMinutes(s.resumen?.blackLeisureMinutes || 0),
          walletBalanceSeconds: s.resumen?.currentWalletBalanceSeconds ?? 0,
          walletStatus: s.resumen?.currentWalletStatus || 'Neutral',
          activity: formatMinutes(s.resumen?.totalActiveMinutes || 0),
          status: s.resumen?.totalActiveMinutes > 0 ? 'Activo' : 'Inactivo'
        };
      });

      const formatPie = (dict) => {
        const total = Object.values(dict).reduce((a, b) => a + b, 0);
        return Object.entries(dict)
          .map(([name, mins]) => ({
            name: name.length > 22 ? name.substring(0, 22) + '...' : name,
            percentage: total > 0 ? Math.round((mins / total) * 100) : 0
          }))
          .sort((a, b) => b.percentage - a.percentage)
          .slice(0, 5);
      };

      setDeviceList(tableData);
      setGlobalMetrics({
        avgActivity: activeDevicesCount > 0 ? sumActiveMins / activeDevicesCount : 0,
        totalWhiteMins: sumWhiteMins,
        totalYellowMins: sumYellowMins,
        totalBlackMins: sumBlackMins,
        totalRedBlocks: sumRedBlocks,
        execData: formatPie(allApps),
        windowData: formatPie(allWindows)
      });
    } catch (error) {
      console.error('Fallo al cargar datos globales', error);
    } finally {
      if (showLoader) setIsLoading(false);
    }
  }, [selectedDate]);

  useEffect(() => {
    fetchData(true);
  }, [fetchData]);

  const refrescar = useCallback(() => fetchData(false), [fetchData]);
  useVisiblePolling(refrescar, 30000, isToday);

  return (
    <div className="min-h-screen bg-slate-50 font-sans text-slate-800">
      <Navbar onRoleChange={setRole} />

      <div className="max-w-6xl mx-auto p-4 sm:p-8 space-y-6">
        <div className="flex flex-wrap justify-between items-start gap-3">
          <div>
            <h1 className="text-2xl font-normal text-slate-900">
              {role === 'Tutor' ? 'Resumen de Actividad' : 'Mi Tiempo de Estudio y Ocio'}
            </h1>
            <p className="text-sm text-slate-500 mt-0.5">{formatFechaLarga(selectedDate)}</p>
          </div>
          <DateFilter value={selectedDate} onChange={setSelectedDate} />
        </div>

        {/* Tarjetas resumen principales */}
        <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-4 gap-4">
          <div className="bg-white rounded-xl border border-emerald-200 p-4 shadow-sm">
            <div className="flex items-center justify-between text-emerald-700 text-xs font-semibold uppercase">
              <span>Tiempo de Estudio</span>
              <BookOpen className="w-4 h-4" />
            </div>
            <p className="text-2xl font-semibold text-slate-900 mt-2">
              {isLoading ? '...' : formatMinutes(globalMetrics.totalWhiteMins)}
            </p>
            <p className="text-xs text-slate-500 mt-1">Suma minutos a la billetera</p>
          </div>

          <div className="bg-white rounded-xl border border-amber-200 p-4 shadow-sm">
            <div className="flex items-center justify-between text-amber-700 text-xs font-semibold uppercase">
              <span>Uso General / Neutro</span>
              <Clock className="w-4 h-4" />
            </div>
            <p className="text-2xl font-semibold text-slate-900 mt-2">
              {isLoading ? '...' : formatMinutes(globalMetrics.totalYellowMins)}
            </p>
            <p className="text-xs text-slate-500 mt-1">No suma ni descuenta tiempo</p>
          </div>

          <div className="bg-white rounded-xl border border-slate-300 p-4 shadow-sm">
            <div className="flex items-center justify-between text-slate-800 text-xs font-semibold uppercase">
              <span>Tiempo de Ocio</span>
              <Gamepad2 className="w-4 h-4" />
            </div>
            <p className="text-2xl font-semibold text-slate-900 mt-2">
              {isLoading ? '...' : formatMinutes(globalMetrics.totalBlackMins)}
            </p>
            <p className="text-xs text-slate-500 mt-1">Usa el tiempo ganado</p>
          </div>

          <div className="bg-white rounded-xl border border-rose-200 p-4 shadow-sm">
            <div className="flex items-center justify-between text-rose-700 text-xs font-semibold uppercase">
              <span>Accesos Bloqueados</span>
              <ShieldAlert className="w-4 h-4" />
            </div>
            <p className="text-2xl font-semibold text-rose-700 mt-2">
              {isLoading ? '...' : globalMetrics.totalRedBlocks}
            </p>
            <p className="text-xs text-slate-500 mt-1">Sitios o programas restringidos</p>
          </div>
        </div>

        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
          <Card title="Programas más usados" icon={PieChart}>
            {globalMetrics.execData.length > 0 ? (
              <AppUsageChart data={globalMetrics.execData} centerText={formatMinutes(globalMetrics.avgActivity)} />
            ) : (
              <div className="h-40 flex items-center justify-center text-slate-400 text-sm">Sin actividad registrada hoy</div>
            )}
          </Card>

          <Card title="Actividades principales del día" icon={PieChart}>
            {globalMetrics.windowData.length > 0 ? (
              <AppUsageChart data={globalMetrics.windowData} />
            ) : (
              <div className="h-40 flex items-center justify-center text-slate-400 text-sm">Sin actividad registrada hoy</div>
            )}
          </Card>
        </div>

        <Card
          title="Computadoras Vinculadas"
          icon={MonitorSmartphone}
          rightAction={
            role === 'Tutor' ? (
              <div className="flex items-center gap-2">
                {familyInfo && !familyInfo.hasFamily && (
                  <button
                    type="button"
                    onClick={() => setIsJoinModalOpen(true)}
                    className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-sky-600 hover:bg-sky-700 text-white text-xs font-semibold rounded-lg cursor-pointer transition-colors"
                  >
                    <Users className="w-3.5 h-3.5" />
                    <span>Unirse</span>
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => setIsPairModalOpen(true)}
                  className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-emerald-600 hover:bg-emerald-700 text-white text-xs font-semibold rounded-lg cursor-pointer transition-colors"
                >
                  <Link2 className="w-3.5 h-3.5" />
                  <span>Vincular PC</span>
                </button>
              </div>
            ) : (
              'Selecciona un equipo para ver su billetera y detalle'
            )
          }
        >
          <DeviceTable devices={deviceList} />
        </Card>
      </div>

      <PairDeviceModal
        isOpen={isPairModalOpen}
        onClose={() => setIsPairModalOpen(false)}
        onPaired={() => { fetchData(false); fetchFamilyInfo(); }}
      />
      <JoinFamilyModal
        isOpen={isJoinModalOpen}
        onClose={() => setIsJoinModalOpen(false)}
        onJoined={() => { fetchData(false); fetchFamilyInfo(); }}
      />
    </div>
  );
}
