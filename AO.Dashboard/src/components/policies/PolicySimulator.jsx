import { useState } from 'react';
import { Sparkles, Play } from 'lucide-react';
import Card from '../dashboard/Card';
import { policyService } from '../../services/policyService';

const RESULT_INFO = {
  WHITE: {
    label: 'Estudio — Suma tiempo',
    badge: 'bg-emerald-100 text-emerald-800 border-emerald-300',
    summary: 'Esta actividad es educativa y sumará minutos de tiempo libre mientras el estudiante esté activo.'
  },
  YELLOW: {
    label: 'Uso Neutro — No afecta el saldo',
    badge: 'bg-amber-100 text-amber-800 border-amber-300',
    summary: 'Se permite siempre sin sumar ni descontar minutos de la billetera.'
  },
  BLACK: {
    label: 'Ocio — Consume saldo disponible',
    badge: 'bg-slate-900 text-white border-slate-950',
    summary: 'Se permite mientras exista tiempo disponible en la billetera y se cierra automáticamente al agotarse.'
  },
  RED: {
    label: 'Bloqueado — Acceso restringido',
    badge: 'bg-rose-100 text-rose-800 border-rose-300',
    summary: 'Este sitio o programa está restringido y se bloqueará de inmediato aunque exista saldo disponible.'
  }
};

const LEVEL_EXPLANATION = {
  1: 'Coincide con tu lista de sitios o programas bloqueados.',
  2: 'Reconocido como una sección específica dentro del navegador.',
  3: 'Reconocido directamente en tu lista de programas o sitios web.',
  4: 'Reconocido automáticamente por las palabras clave del título.',
  5: 'Aún no está registrado en tus listas; si el estudiante lo usa, aparecerá en "Por Clasificar".'
};

const QUICK_EXAMPLES = [
  'khanacademy.org',
  'Fracciones heterogéneas matemáticas - YouTube',
  'geogebra',
  'Jugando Blox Fruits en Roblox - YouTube',
  'poki.com',
  'omegle.com'
];

export default function PolicySimulator() {
  const [query, setQuery] = useState('Fracciones heterogéneas matemáticas - YouTube');
  const [result, setResult] = useState(null);
  const [isSimulating, setIsSimulating] = useState(false);

  const runSimulation = async (textToEvaluate) => {
    if (!textToEvaluate?.trim()) return;
    setIsSimulating(true);
    try {
      const res = await policyService.simulate(textToEvaluate.trim());
      setResult(res);
    } catch {
      setResult(null);
    } finally {
      setIsSimulating(false);
    }
  };

  const handleSubmit = async (e) => {
    e.preventDefault();
    await runSimulation(query);
  };

  const handleQuickExample = (sample) => {
    setQuery(sample);
    runSimulation(sample);
  };

  const info = result ? RESULT_INFO[result.colorName] || RESULT_INFO.YELLOW : null;

  return (
    <Card
      title="Probador Rápido"
      icon={Sparkles}
      rightAction="Comprueba cómo clasificará el sistema cualquier programa, web o video"
    >
      <form onSubmit={handleSubmit} className="flex flex-col sm:flex-row gap-2.5">
        <input
          type="text"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder="Escribe un programa, página web o título de video (ej. roblox, word, khanacademy.org)..."
          className="flex-1 px-3.5 py-2 text-sm border border-slate-300 rounded-lg focus:outline-none focus:ring-2 focus:ring-emerald-500/30"
        />
        <button
          type="submit"
          disabled={isSimulating || !query.trim()}
          className="inline-flex items-center justify-center gap-1.5 px-5 py-2 bg-emerald-600 hover:bg-emerald-700 disabled:opacity-50 text-white text-sm font-semibold rounded-lg cursor-pointer"
        >
          <Play className="w-4 h-4" />
          <span>{isSimulating ? 'Comprobando...' : 'Comprobar'}</span>
        </button>
      </form>

      <div className="flex flex-wrap items-center gap-1.5 mt-2.5">
        <span className="text-[11px] text-slate-400 mr-1">Ejemplos rápidos:</span>
        {QUICK_EXAMPLES.map((ex) => (
          <button
            key={ex}
            type="button"
            onClick={() => handleQuickExample(ex)}
            className="text-[11px] px-2.5 py-0.5 rounded-full bg-slate-100 hover:bg-slate-200 text-slate-600 transition-colors cursor-pointer"
          >
            {ex}
          </button>
        ))}
      </div>

      {result && info && (
        <div className="mt-4 p-4 rounded-xl bg-slate-50 border border-slate-200 space-y-1.5">
          <div className="flex flex-wrap items-center gap-2">
            <span className={`px-3 py-0.5 text-xs font-bold rounded-full border ${info.badge}`}>
              {info.label}
            </span>
            {result.isGrayZoneFallback && (
              <span className="text-xs px-2.5 py-0.5 rounded-full bg-amber-100 text-amber-800 font-medium">
                Nuevo / Sin clasificar aún
              </span>
            )}
          </div>

          <p className="text-xs text-slate-700 font-medium">{info.summary}</p>
          <p className="text-xs text-slate-500">
            {LEVEL_EXPLANATION[result.levelNumber] || ''}
          </p>

          {result.matchedLexicalTokens?.length > 0 && (
            <p className="text-xs text-indigo-700">
              Palabras clave reconocidas: <strong>{result.matchedLexicalTokens.join(', ')}</strong>
            </p>
          )}
        </div>
      )}
    </Card>
  );
}
