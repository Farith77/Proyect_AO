import { Trash2 } from 'lucide-react';
import { policyService } from '../../services/policyService';

const formatDuration = (seconds) => {
  if (!seconds) return '0s';
  const mins = Math.floor(seconds / 60);
  const secs = Math.round(seconds % 60);
  return mins > 0 ? `${mins}m ${secs}s` : `${secs}s`;
};

export default function GrayZoneTable({ items, onRefresh }) {
  const handleOneClickClassify = async (item, targetColorInt) => {
    await policyService.classifyGrayZoneResource(item.id, {
      targetColor: targetColorInt,
      createExplicitRule: true,
      ruleScope: 2,
      customPattern: `*${item.windowTitle}*`,
      trainNaiveBayesTokens: true,
      trainingWeight: 15
    });
    if (onRefresh) onRefresh();
  };

  const handleDismiss = async (id) => {
    await policyService.deleteGrayZoneResource(id);
    if (onRefresh) onRefresh();
  };

  if (!items || items.length === 0) {
    return (
      <div className="p-8 text-center text-sm text-slate-500">
        ¡Todo al día! No hay actividades nuevas pendientes de clasificar.
      </div>
    );
  }

  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm text-left">
        <thead className="text-xs text-slate-500 border-b border-slate-200">
          <tr>
            <th className="pb-3 font-medium">Tiempo de uso</th>
            <th className="pb-3 font-medium">Programa</th>
            <th className="pb-3 font-medium">Actividad / Ventana</th>
            <th className="pb-3 font-medium">Equipo</th>
            <th className="pb-3 font-medium text-right">Clasificar en 1 clic</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-100 text-xs">
          {items.map((item) => (
            <tr key={item.id} className="hover:bg-slate-50/80">
              <td className="py-3.5 font-mono font-semibold text-amber-700">
                {formatDuration(item.totalSecondsUsed)}
              </td>
              <td className="py-3.5 font-semibold text-slate-800">{item.processName}</td>
              <td className="py-3.5 text-slate-600 max-w-md truncate" title={item.windowTitle}>
                {item.windowTitle}
              </td>
              <td className="py-3.5 font-mono text-slate-500">{item.workstationId}</td>
              <td className="py-3.5 text-right">
                <div className="inline-flex items-center gap-1.5">
                  <button
                    onClick={() => handleOneClickClassify(item, 0)}
                    className="px-2.5 py-1 rounded-md bg-emerald-600 hover:bg-emerald-700 text-white font-semibold cursor-pointer"
                    title="Marcar como actividad de estudio"
                  >
                    Estudio
                  </button>
                  <button
                    onClick={() => handleOneClickClassify(item, 1)}
                    className="px-2.5 py-1 rounded-md bg-amber-500 hover:bg-amber-600 text-white font-semibold cursor-pointer"
                    title="Marcar como herramienta general neutra"
                  >
                    Neutro
                  </button>
                  <button
                    onClick={() => handleOneClickClassify(item, 2)}
                    className="px-2.5 py-1 rounded-md bg-slate-800 hover:bg-slate-900 text-white font-semibold cursor-pointer"
                    title="Marcar como entretenimiento / ocio"
                  >
                    Ocio
                  </button>
                  <button
                    onClick={() => handleOneClickClassify(item, 3)}
                    className="px-2.5 py-1 rounded-md bg-rose-600 hover:bg-rose-700 text-white font-semibold cursor-pointer"
                    title="Bloquear permanentemente"
                  >
                    Bloquear
                  </button>
                  <button
                    onClick={() => handleDismiss(item.id)}
                    className="p-1 text-slate-400 hover:text-rose-600 cursor-pointer ml-1"
                    title="Descartar de la lista"
                  >
                    <Trash2 className="w-4 h-4" />
                  </button>
                </div>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
