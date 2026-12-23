import { ResponsiveContainer, AreaChart, Area, XAxis, YAxis, Tooltip, ReferenceLine } from 'recharts';

export default function WalletHistoryChart({ data }) {
  if (!data || data.length === 0) {
    return (
      <div className="h-44 flex items-center justify-center text-slate-400 text-sm">
        Sin transacciones de billetera registradas en esta fecha
      </div>
    );
  }

  const chartData = data.map((d) => ({
    time: d.time,
    balanceMinutes: Number(((d.balanceAfterSeconds || 0) / 60).toFixed(1)),
    deltaMinutes: Number(((d.deltaSeconds || 0) / 60).toFixed(1)),
    process: d.processName,
    type: d.type
  }));

  return (
    <div className="h-48 w-full mt-2">
      <ResponsiveContainer width="100%" height="100%">
        <AreaChart data={chartData} margin={{ top: 8, right: 12, left: -16, bottom: 0 }}>
          <defs>
            <linearGradient id="walletBalanceGrad" x1="0" y1="0" x2="0" y2="1">
              <stop offset="5%" stopColor="#10b981" stopOpacity={0.35} />
              <stop offset="95%" stopColor="#10b981" stopOpacity={0.02} />
            </linearGradient>
          </defs>
          <XAxis dataKey="time" tick={{ fontSize: 11, fill: '#64748b' }} />
          <YAxis tick={{ fontSize: 11, fill: '#64748b' }} unit="m" />
          <ReferenceLine y={0} stroke="#ef4444" strokeDasharray="3 3" />
          <Tooltip
            formatter={(value) => [`${value} min`, 'Saldo']}
            labelFormatter={(label) => `Hora: ${label}`}
          />
          <Area
            type="monotone"
            dataKey="balanceMinutes"
            stroke="#059669"
            strokeWidth={2}
            fill="url(#walletBalanceGrad)"
          />
        </AreaChart>
      </ResponsiveContainer>
    </div>
  );
}
