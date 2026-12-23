import { useState, useEffect, useCallback } from 'react';
import { Inbox, RefreshCw } from 'lucide-react';
import Navbar from '../components/dashboard/Navbar';
import Card from '../components/dashboard/Card';
import GrayZoneTable from '../components/grayzone/GrayZoneTable';
import { policyService } from '../services/policyService';

export default function GrayZonePage() {
  const [items, setItems] = useState([]);
  const [includeResolved, setIncludeResolved] = useState(false);

  const loadGrayZone = useCallback(async () => {
    try {
      const data = await policyService.getGrayZoneResources(null, includeResolved).catch(() => []);
      setItems(data);
    } catch (err) {
      console.error('Error al cargar actividades nuevas', err);
    }
  }, [includeResolved]);

  useEffect(() => {
    loadGrayZone();
  }, [loadGrayZone]);

  return (
    <div className="min-h-screen bg-slate-50 font-sans text-slate-800">
      <Navbar />
      <main className="max-w-6xl mx-auto p-4 sm:p-8 space-y-6">
        <div className="flex flex-wrap items-center justify-between gap-4">
          <div>
            <h1 className="text-2xl font-medium text-slate-900">
              Actividades Nuevas por Clasificar
            </h1>
            <p className="text-sm text-slate-500 mt-0.5">
              Aquí aparecen los programas o páginas que el sistema aún no conoce. Clasifícalos con un solo clic para que el sistema aprenda cómo tratarlos.
            </p>
          </div>

          <div className="flex items-center gap-3">
            <label className="flex items-center gap-1.5 text-xs text-slate-600 cursor-pointer">
              <input
                type="checkbox"
                checked={includeResolved}
                onChange={(e) => setIncludeResolved(e.target.checked)}
                className="rounded border-slate-300"
              />
              <span>Ver también las ya clasificadas</span>
            </label>

            <button
              onClick={loadGrayZone}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-white border border-slate-300 hover:bg-slate-50 rounded-lg text-xs font-medium cursor-pointer"
            >
              <RefreshCw className="w-3.5 h-3.5" />
              <span>Actualizar</span>
            </button>
          </div>
        </div>

        <Card
          title={`Pendientes de revisión (${items.length})`}
          icon={Inbox}
          rightAction="Ordenadas desde la más usada"
        >
          <GrayZoneTable items={items} onRefresh={loadGrayZone} />
        </Card>
      </main>
    </div>
  );
}
