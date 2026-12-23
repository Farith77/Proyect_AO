import { useState, useEffect, useCallback } from 'react';
import { Sliders } from 'lucide-react';
import Navbar from '../components/dashboard/Navbar';
import Card from '../components/dashboard/Card';
import PolicyColorTabs from '../components/policies/PolicyColorTabs';
import PolicySimulator from '../components/policies/PolicySimulator';
import { policyService } from '../services/policyService';

export default function PoliciesPage() {
  const [rules, setRules] = useState([]);
  const [tokens, setTokens] = useState([]);

  const loadData = useCallback(async () => {
    try {
      const [rulesData, tokensData] = await Promise.all([
        policyService.getRules().catch(() => []),
        policyService.getTokens().catch(() => [])
      ]);
      setRules(rulesData);
      setTokens(tokensData);
    } catch (err) {
      console.error('Error al cargar reglas y palabras clave', err);
    }
  }, []);

  useEffect(() => {
    loadData();
  }, [loadData]);

  return (
    <div className="min-h-screen bg-slate-50 font-sans text-slate-800">
      <Navbar />
      <main className="max-w-6xl mx-auto p-4 sm:p-8 space-y-6">
        <div>
          <h1 className="text-2xl font-medium text-slate-900">
            Reglas de Uso y Palabras Clave
          </h1>
          <p className="text-sm text-slate-500 mt-0.5">
            Configura qué programas y sitios web suman tiempo de estudio, cuáles consumen tiempo de ocio y cuáles están bloqueados.
          </p>
        </div>

        <PolicySimulator />

        <Card
          title="Listado de Programas, Sitios Web y Palabras Clave"
          icon={Sliders}
          rightAction="Los cambios se aplican al instante en las computadoras"
        >
          <PolicyColorTabs rules={rules} tokens={tokens} onRefresh={loadData} />
        </Card>
      </main>
    </div>
  );
}
