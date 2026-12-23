import { useState } from 'react';
import { Plus, Trash2, Search, BookOpen } from 'lucide-react';
import { policyService } from '../../services/policyService';

const COLOR_TABS = [
  { id: 0, key: 'WHITE', label: 'Estudio (Suma tiempo)', badge: 'bg-emerald-50 text-emerald-700 border-emerald-200' },
  { id: 1, key: 'YELLOW', label: 'Neutro (Herramientas)', badge: 'bg-amber-50 text-amber-700 border-amber-200' },
  { id: 2, key: 'BLACK', label: 'Ocio (Usa saldo)', badge: 'bg-slate-800 text-white border-slate-900' },
  { id: 3, key: 'RED', label: 'Bloqueados', badge: 'bg-rose-50 text-rose-700 border-rose-200' },
  { id: 'LEXICAL', key: 'LEXICAL', label: 'Palabras Clave (Videos y Búsquedas)', badge: 'bg-indigo-50 text-indigo-700 border-indigo-200' }
];

const SCOPE_LABELS = {
  0: 'Programa instalado',
  1: 'Sitio web completo',
  2: 'Sección específica del navegador'
};

export default function PolicyColorTabs({ rules, tokens, onRefresh }) {
  const [activeTab, setActiveTab] = useState(0);
  const [searchText, setSearchText] = useState('');

  // Estado formulario nueva regla
  const [newScope, setNewScope] = useState(1);
  const [newProcess, setNewProcess] = useState('');
  const [newPattern, setNewPattern] = useState('');
  const [newPriority] = useState(10);
  const [newDesc, setNewDesc] = useState('');

  // Estado formulario nueva palabra o frase clave
  const [tokenText, setTokenText] = useState('');
  const [tokenCategory, setTokenCategory] = useState('WHITE');

  const isLexicalTab = activeTab === 'LEXICAL';

  const filteredRules = (rules || []).filter((r) => {
    if (r.color !== activeTab) return false;
    if (!searchText.trim()) return true;
    const q = searchText.toLowerCase();
    return (
      (r.processName && r.processName.toLowerCase().includes(q)) ||
      (r.pattern && r.pattern.toLowerCase().includes(q)) ||
      (r.description && r.description.toLowerCase().includes(q))
    );
  });

  const filteredTokens = (tokens || []).filter((t) => {
    if (!searchText.trim()) return true;
    return t.token.toLowerCase().includes(searchText.toLowerCase());
  });

  const handleAddRule = async (e) => {
    e.preventDefault();
    let proc = newProcess?.trim() || null;
    let pat = newPattern?.trim() || null;

    if (Number(newScope) === 2) {
      if (!proc) proc = 'chrome.exe';
      if (pat && !pat.includes('*')) pat = `*${pat}*`;
    }

    await policyService.createRule({
      color: Number(activeTab),
      scope: Number(newScope),
      processName: proc,
      pattern: pat,
      priority: Number(newPriority),
      isEnabled: true,
      description: newDesc || null
    });
    setNewProcess('');
    setNewPattern('');
    setNewDesc('');
    if (onRefresh) onRefresh();
  };

  const handleChangeRuleColor = async (rule, targetColor) => {
    await policyService.updateRule(rule.id, {
      color: Number(targetColor),
      scope: rule.scope,
      processName: rule.processName,
      pattern: rule.pattern,
      priority: rule.priority,
      isEnabled: rule.isEnabled,
      description: rule.description
    });
    if (onRefresh) onRefresh();
  };

  const handleDeleteRule = async (id) => {
    await policyService.deleteRule(id);
    if (onRefresh) onRefresh();
  };

  const handleUpsertToken = async (e) => {
    e.preventDefault();
    if (!tokenText.trim()) return;
    await policyService.upsertToken({
      token: tokenText,
      whiteCount: tokenCategory === 'WHITE' ? 20 : 0,
      blackCount: tokenCategory === 'BLACK' ? 20 : 0,
      redCount: tokenCategory === 'RED' ? 30 : 0
    });
    setTokenText('');
    if (onRefresh) onRefresh();
  };

  const handleDeleteToken = async (id) => {
    await policyService.deleteToken(id);
    if (onRefresh) onRefresh();
  };

  const getDominantTokenBadge = (tok) => {
    if (tok.redCount > tok.whiteCount && tok.redCount > tok.blackCount) {
      return { label: 'Bloqueado', style: 'bg-rose-50 text-rose-700 border-rose-200' };
    }
    if (tok.whiteCount >= tok.blackCount) {
      return { label: 'Estudio', style: 'bg-emerald-50 text-emerald-700 border-emerald-200' };
    }
    return { label: 'Ocio', style: 'bg-slate-800 text-white border-slate-900' };
  };

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-200 pb-3">
        <div className="flex flex-wrap gap-2">
          {COLOR_TABS.map((tab) => (
            <button
              key={tab.key}
              onClick={() => setActiveTab(tab.id)}
              className={`px-3.5 py-1.5 rounded-lg text-xs font-semibold border transition-all cursor-pointer ${
                activeTab === tab.id
                  ? `${tab.badge} ring-2 ring-slate-900/10`
                  : 'bg-white text-slate-600 border-slate-200 hover:bg-slate-50'
              }`}
            >
              {tab.label}
            </button>
          ))}
        </div>

        <div className="relative w-64">
          <Search className="w-4 h-4 text-slate-400 absolute left-3 top-2.5" />
          <input
            type="text"
            placeholder="Buscar programa, web o palabra..."
            value={searchText}
            onChange={(e) => setSearchText(e.target.value)}
            className="w-full pl-9 pr-3 py-1.5 text-xs border border-slate-300 rounded-lg"
          />
        </div>
      </div>

      {!isLexicalTab ? (
        <>
          <form onSubmit={handleAddRule} className="grid grid-cols-1 md:grid-cols-6 gap-2.5 bg-slate-50 p-3.5 rounded-xl border border-slate-200">
            <div>
              <label className="block text-[11px] font-medium text-slate-500 mb-1">Tipo</label>
              <select
                value={newScope}
                onChange={(e) => setNewScope(Number(e.target.value))}
                className="w-full px-2.5 py-1.5 text-xs border border-slate-300 rounded-lg bg-white"
              >
                <option value={1}>Sitio web</option>
                <option value={0}>Programa (.exe)</option>
                <option value={2}>Texto en navegador</option>
              </select>
            </div>

            {newScope === 0 ? (
              <div className="md:col-span-3">
                <label className="block text-[11px] font-medium text-slate-500 mb-1">Nombre del programa</label>
                <input
                  type="text"
                  value={newProcess}
                  onChange={(e) => setNewProcess(e.target.value)}
                  placeholder="Ej: winword.exe, geogebra.exe, steam.exe"
                  required
                  className="w-full px-2.5 py-1.5 text-xs border border-slate-300 rounded-lg bg-white"
                />
              </div>
            ) : (
              <div className="md:col-span-3">
                <label className="block text-[11px] font-medium text-slate-500 mb-1">
                  {newScope === 1 ? 'Dirección del sitio web' : 'Frase o dirección que aparece en la pestaña'}
                </label>
                <input
                  type="text"
                  value={newPattern}
                  onChange={(e) => setNewPattern(e.target.value)}
                  placeholder={newScope === 1 ? 'Ej: khanacademy.org, roblox.com' : 'Ej: classroom.google.com'}
                  required
                  className="w-full px-2.5 py-1.5 text-xs border border-slate-300 rounded-lg bg-white"
                />
              </div>
            )}

            <div>
              <label className="block text-[11px] font-medium text-slate-500 mb-1">Nota (opcional)</label>
              <input
                type="text"
                value={newDesc}
                onChange={(e) => setNewDesc(e.target.value)}
                placeholder="Ej: Aula del colegio"
                className="w-full px-2.5 py-1.5 text-xs border border-slate-300 rounded-lg bg-white"
              />
            </div>

            <div className="flex items-end">
              <button
                type="submit"
                className="w-full inline-flex items-center justify-center gap-1.5 px-3 py-1.5 bg-slate-900 hover:bg-slate-800 text-white text-xs font-semibold rounded-lg cursor-pointer"
              >
                <Plus className="w-3.5 h-3.5" />
                <span>Agregar</span>
              </button>
            </div>
          </form>

          <div className="overflow-x-auto">
            <table className="w-full text-sm text-left">
              <thead className="text-xs text-slate-500 border-b border-slate-200">
                <tr>
                  <th className="pb-2 font-medium">Tipo</th>
                  <th className="pb-2 font-medium">Programa / Sitio Web</th>
                  <th className="pb-2 font-medium">Descripción</th>
                  <th className="pb-2 font-medium">Cambiar Categoría</th>
                  <th className="pb-2 text-right font-medium">Eliminar</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 text-xs">
                {filteredRules.map((rule) => (
                  <tr key={rule.id} className="hover:bg-slate-50">
                    <td className="py-3 font-medium text-slate-600">
                      {SCOPE_LABELS[rule.scope] || 'Regla'}
                    </td>
                    <td className="py-3 font-mono text-slate-900 font-medium">
                      {rule.scope === 0 ? rule.processName : (rule.pattern || '').replaceAll('*', '')}
                    </td>
                    <td className="py-3 text-slate-500">{rule.description || '—'}</td>
                    <td className="py-3">
                      <select
                        value={rule.color}
                        onChange={(e) => handleChangeRuleColor(rule, e.target.value)}
                        className="px-2.5 py-1 text-xs border border-slate-200 rounded-lg bg-white"
                      >
                        <option value={0}>Estudio</option>
                        <option value={1}>Neutro</option>
                        <option value={2}>Ocio</option>
                        <option value={3}>Bloqueado</option>
                      </select>
                    </td>
                    <td className="py-3 text-right">
                      <button
                        onClick={() => handleDeleteRule(rule.id)}
                        className="text-rose-600 hover:text-rose-800 p-1 cursor-pointer"
                        title="Eliminar regla"
                      >
                        <Trash2 className="w-4 h-4" />
                      </button>
                    </td>
                  </tr>
                ))}
                {filteredRules.length === 0 && (
                  <tr>
                    <td colSpan={5} className="py-6 text-center text-slate-400">
                      No hay elementos registrados en esta categoría.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      ) : (
        <>
          <form onSubmit={handleUpsertToken} className="grid grid-cols-1 md:grid-cols-5 gap-2.5 bg-indigo-50/50 p-3.5 rounded-xl border border-indigo-100">
            <div className="md:col-span-3">
              <label className="block text-[11px] font-medium text-slate-600 mb-1">
                Palabra o frase clave en títulos de videos o búsquedas (1 a 3 palabras)
              </label>
              <input
                type="text"
                value={tokenText}
                onChange={(e) => setTokenText(e.target.value)}
                placeholder="Ej: historia del perú, ecuaciones, free fire, blox fruits..."
                required
                className="w-full px-2.5 py-1.5 text-xs border border-slate-300 rounded-lg bg-white"
              />
            </div>
            <div>
              <label className="block text-[11px] font-medium text-slate-600 mb-1">Clasificar como</label>
              <select
                value={tokenCategory}
                onChange={(e) => setTokenCategory(e.target.value)}
                className="w-full px-2.5 py-1.5 text-xs border border-slate-300 rounded-lg bg-white"
              >
                <option value="WHITE">Estudio (Suma tiempo)</option>
                <option value="BLACK">Ocio (Usa saldo)</option>
                <option value="RED">Bloqueado (Prohibido)</option>
              </select>
            </div>
            <div className="flex items-end">
              <button
                type="submit"
                className="w-full inline-flex items-center justify-center gap-1.5 px-3 py-1.5 bg-indigo-600 hover:bg-indigo-700 text-white text-xs font-semibold rounded-lg cursor-pointer"
              >
                <BookOpen className="w-3.5 h-3.5" />
                <span>Guardar Palabra</span>
              </button>
            </div>
          </form>

          <div className="overflow-x-auto">
            <table className="w-full text-sm text-left">
              <thead className="text-xs text-slate-500 border-b border-slate-200">
                <tr>
                  <th className="pb-2 font-medium">Palabra o Frase Clave</th>
                  <th className="pb-2 font-medium">Categoría Asignada</th>
                  <th className="pb-2 text-right font-medium">Eliminar</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 text-xs">
                {filteredTokens.map((tok) => {
                  const badge = getDominantTokenBadge(tok);
                  return (
                    <tr key={tok.id} className="hover:bg-slate-50">
                      <td className="py-2.5 font-semibold text-slate-900">{tok.token}</td>
                      <td className="py-2.5">
                        <span className={`px-2.5 py-0.5 rounded-full text-[11px] font-semibold border ${badge.style}`}>
                          {badge.label}
                        </span>
                      </td>
                      <td className="py-2.5 text-right">
                        <button
                          onClick={() => handleDeleteToken(tok.id)}
                          className="text-rose-600 hover:text-rose-800 p-1 cursor-pointer"
                        >
                          <Trash2 className="w-4 h-4" />
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </>
      )}
    </div>
  );
}
