using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AO.Core.Models;
using AO.Server.Data;
using AO.Server.DTOs.Dashboard;
using AO.Server.DTOs.Regulation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace AO.Server.Services;

/// <summary>
/// Servicio de analítica del dashboard (RF-13).
/// Incluye métricas de tiempo por color de política (WHITE, YELLOW, BLACK, RED) y curva histórica de saldo/deuda.
/// </summary>
public class MetricsAnalyticsService : IMetricsAnalyticsService
{
    private readonly TelemetryDbContext _context;
    private readonly IMemoryCache _cache;
    private const double SegundosPorMuestra = 5.0;

    private static readonly TimeSpan OffsetPeru = TimeSpan.FromHours(-5);
    private static readonly TimeSpan TtlHoy = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TtlPasado = TimeSpan.FromHours(1);
    private const int MuestreoBackground = 4;

    public MetricsAnalyticsService(TelemetryDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
    }

    private static (DateTime inicioUtc, DateTime finUtc) RangoDiaPeru(DateTime fecha)
    {
        var inicioUtc = DateTime.SpecifyKind(fecha.Date - OffsetPeru, DateTimeKind.Utc);
        var finUtc = inicioUtc.AddDays(1).AddTicks(-1);
        return (inicioUtc, finUtc);
    }

    private static DateTime AHoraPeru(DateTime utc) => utc.Add(OffsetPeru);

    private static bool EsHoyPeru(DateTime fecha) => fecha.Date == AHoraPeru(DateTime.UtcNow).Date;

    private Task<T> ConCache<T>(string metodo, string macAddress, DateTime fecha, Func<Task<T>> factory, string? extra = null)
    {
        var key = $"metrics:{metodo}:{macAddress}:{fecha:yyyy-MM-dd}:{extra}";
        return _cache.GetOrCreateAsync(key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = EsHoyPeru(fecha) ? TtlHoy : TtlPasado;
            return factory();
        })!;
    }

    public Task<DailySummaryDto> ObtenerResumenDiarioAsync(string macAddress, DateTime fecha)
        => ConCache(nameof(ObtenerResumenDiarioAsync), macAddress, fecha, () => ResumenDiarioCoreAsync(macAddress, fecha));

    private async Task<DailySummaryDto> ResumenDiarioCoreAsync(string macAddress, DateTime fecha)
    {
        var (inicioDia, finDia) = RangoDiaPeru(fecha);

        var registros = await _context.TelemetryRecords
            .AsNoTracking()
            .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia)
            .OrderBy(t => t.DeviceTimestamp)
            .Select(t => new { t.DeviceTimestamp, t.ProcessName, t.CpuPercentage, t.RamUsageMb, t.EvaluatedColor })
            .ToListAsync();

        var walletState = await _context.WalletStates
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.WorkstationId == macAddress);

        if (!registros.Any())
        {
            return new DailySummaryDto
            {
                MacAddress = macAddress,
                Date = fecha,
                CurrentWalletBalanceSeconds = walletState?.BalanceSeconds ?? 0,
                CurrentWalletStatus = walletState?.Status.ToString() ?? "Neutral",
                ConversionRateR = walletState?.ConversionRateR ?? 0.5,
                PenaltyFactorP = walletState?.PenaltyFactorP ?? 2.0
            };
        }

        var registrosActivosList = registros.Where(r => r.ProcessName != "idle.exe").ToList();
        int countInactivos = registros.Count - registrosActivosList.Count;

        double totalActiveMinutes = (registrosActivosList.Count * SegundosPorMuestra) / 60.0;
        double totalIdleMinutes = (countInactivos * SegundosPorMuestra) / 60.0;

        double whiteMinutes = (registrosActivosList.Count(r => r.EvaluatedColor == ListColor.White) * SegundosPorMuestra) / 60.0;
        double yellowMinutes = (registrosActivosList.Count(r => r.EvaluatedColor == ListColor.Yellow) * SegundosPorMuestra) / 60.0;
        double blackMinutes = (registrosActivosList.Count(r => r.EvaluatedColor == ListColor.Black) * SegundosPorMuestra) / 60.0;
        int redBlocks = registrosActivosList.Count(r => r.EvaluatedColor == ListColor.Red);

        double avgCpu = registrosActivosList.Any() ? registrosActivosList.Average(r => r.CpuPercentage) : 0.0;
        double avgRamGb = registrosActivosList.Any() ? registrosActivosList.Average(r => r.RamUsageMb) / 1024.0 : 0.0;

        double avgBgWindows = 0.0;
        if (registrosActivosList.Any())
        {
            avgBgWindows = await _context.Database
                .SqlQuery<double?>($@"
                    SELECT AVG(COALESCE(jsonb_array_length(""BackgroundWindows""), 0))::float8 AS ""Value""
                    FROM ""TelemetryRecords""
                    WHERE ""WorkstationId"" = {macAddress}
                      AND ""DeviceTimestamp"" >= {inicioDia} AND ""DeviceTimestamp"" <= {finDia}
                      AND ""ProcessName"" <> 'idle.exe'")
                .SingleOrDefaultAsync() ?? 0.0;
        }

        int contextSwitches = 0;
        string? lastProcess = null;
        int currentStreak = 0;
        int maxStreak = 0;

        foreach (var r in registros)
        {
            if (r.ProcessName == "idle.exe")
            {
                if (currentStreak > maxStreak) maxStreak = currentStreak;
                currentStreak = 0;
            }
            else
            {
                if (lastProcess != null && r.ProcessName != lastProcess)
                {
                    contextSwitches++;
                    if (currentStreak > maxStreak) maxStreak = currentStreak;
                    currentStreak = 1;
                }
                else
                {
                    currentStreak++;
                }
                lastProcess = r.ProcessName;
            }
        }
        if (currentStreak > maxStreak) maxStreak = currentStreak;

        double longestFocusMinutes = (maxStreak * SegundosPorMuestra) / 60.0;

        string firstTime = AHoraPeru(registros.First().DeviceTimestamp).ToString("HH:mm");
        string lastTime = AHoraPeru(registros.Last().DeviceTimestamp).ToString("HH:mm");

        return new DailySummaryDto
        {
            MacAddress = macAddress,
            Date = fecha,
            TotalActiveMinutes = Math.Round(totalActiveMinutes, 2),
            TotalIdleMinutes = Math.Round(totalIdleMinutes, 2),
            AverageCpu = Math.Round(avgCpu, 1),
            AverageRamGb = Math.Round(avgRamGb, 1),
            ContextSwitches = contextSwitches,
            AverageBackgroundWindows = Math.Round(avgBgWindows, 1),
            LongestFocusBlockMinutes = Math.Round(longestFocusMinutes, 1),
            FirstRecordTime = firstTime,
            LastRecordTime = lastTime,
            WhiteProductiveMinutes = Math.Round(whiteMinutes, 2),
            YellowNeutralMinutes = Math.Round(yellowMinutes, 2),
            BlackLeisureMinutes = Math.Round(blackMinutes, 2),
            RedBlockCount = redBlocks,
            CurrentWalletBalanceSeconds = walletState?.BalanceSeconds ?? 0.0,
            CurrentWalletStatus = walletState?.Status.ToString() ?? "Neutral",
            ConversionRateR = walletState?.ConversionRateR ?? 0.5,
            PenaltyFactorP = walletState?.PenaltyFactorP ?? 2.0
        };
    }

    public Task<List<AppUsageDistributionDto>> ObtenerDistribucionUsoAppsAsync(string macAddress, DateTime fecha)
        => ConCache(nameof(ObtenerDistribucionUsoAppsAsync), macAddress, fecha, async () =>
        {
            var (inicioDia, finDia) = RangoDiaPeru(fecha);

            var grupos = await _context.TelemetryRecords
                .AsNoTracking()
                .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia && t.ProcessName != "idle.exe")
                .GroupBy(t => t.ProcessName)
                .Select(g => new { Key = g.Key, Count = g.Count() })
                .ToListAsync();

            return ADistribucion(grupos.Select(g => (g.Key, g.Count)), top: null);
        });

    public Task<List<AppUsageDistributionDto>> ObtenerDistribucionVentanasAsync(string macAddress, DateTime fecha)
        => ConCache(nameof(ObtenerDistribucionVentanasAsync), macAddress, fecha, async () =>
        {
            var (inicioDia, finDia) = RangoDiaPeru(fecha);

            var grupos = await _context.TelemetryRecords
                .AsNoTracking()
                .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia && t.ProcessName != "idle.exe")
                .GroupBy(t => (t.WindowTitle == null || t.WindowTitle.Trim() == "") ? t.ProcessName : t.WindowTitle)
                .Select(g => new { Key = g.Key, Count = g.Count() })
                .ToListAsync();

            return ADistribucion(grupos.Select(g => (g.Key, g.Count)), top: 10);
        });

    public Task<List<ColorUsageDistributionDto>> ObtenerDistribucionPorColorAsync(string macAddress, DateTime fecha)
        => ConCache(nameof(ObtenerDistribucionPorColorAsync), macAddress, fecha, async () =>
        {
            var (inicioDia, finDia) = RangoDiaPeru(fecha);

            var grupos = await _context.TelemetryRecords
                .AsNoTracking()
                .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia && t.ProcessName != "idle.exe")
                .GroupBy(t => t.EvaluatedColor)
                .Select(g => new { Color = g.Key, Count = g.Count() })
                .ToListAsync();

            int total = grupos.Sum(g => g.Count);
            if (total == 0) return new List<ColorUsageDistributionDto>();

            return grupos
                .Select(g => new ColorUsageDistributionDto(
                    Color: g.Color.ToString().ToUpperInvariant(),
                    TimeSpentMinutes: Math.Round((g.Count * SegundosPorMuestra) / 60.0, 2),
                    Percentage: Math.Round(((double)g.Count / total) * 100.0, 1)))
                .OrderByDescending(x => x.Percentage)
                .ToList();
        });

    public Task<List<WalletHistoryPointDto>> ObtenerHistorialBilleteraAsync(string macAddress, DateTime fecha, int limite = 100)
        => ConCache(nameof(ObtenerHistorialBilleteraAsync), macAddress, fecha, async () =>
        {
            var (inicioDia, finDia) = RangoDiaPeru(fecha);

            var txs = await _context.WalletTransactions
                .AsNoTracking()
                .Where(t => t.WorkstationId == macAddress && t.TimestampUtc >= inicioDia && t.TimestampUtc <= finDia)
                .OrderByDescending(t => t.TimestampUtc)
                .Take(limite)
                .ToListAsync();

            return txs
                .OrderBy(t => t.TimestampUtc)
                .Select(t => new WalletHistoryPointDto(
                    Time: AHoraPeru(t.TimestampUtc).ToString("HH:mm:ss"),
                    TimestampUtc: t.TimestampUtc,
                    Type: t.Type.ToString(),
                    DeltaSeconds: Math.Round(t.DeltaSeconds, 2),
                    BalanceAfterSeconds: Math.Round(t.BalanceAfterSeconds, 2),
                    ProcessName: t.ProcessName,
                    WindowTitle: t.WindowTitle,
                    Color: t.AppliedColor.ToString().ToUpperInvariant()))
                .ToList();
        }, extra: limite.ToString());

    private static List<AppUsageDistributionDto> ADistribucion(IEnumerable<(string Key, int Count)> grupos, int? top)
    {
        var lista = grupos.ToList();
        if (!lista.Any()) return new List<AppUsageDistributionDto>();

        var totalRegistros = lista.Sum(g => g.Count);

        var resultado = lista
            .Select(g => new AppUsageDistributionDto
            {
                ProcessName = g.Key,
                TimeSpentMinutes = Math.Round((g.Count * SegundosPorMuestra) / 60.0, 2),
                Percentage = Math.Round(((double)g.Count / totalRegistros) * 100, 1)
            })
            .OrderByDescending(x => x.Percentage);

        return (top.HasValue ? resultado.Take(top.Value) : resultado).ToList();
    }

    public Task<List<TimelineSegmentDto>> ObtenerLineaTiempoDiaAsync(string macAddress, DateTime fecha)
        => ConCache(nameof(ObtenerLineaTiempoDiaAsync), macAddress, fecha, () => LineaTiempoCoreAsync(macAddress, fecha));

    private async Task<List<TimelineSegmentDto>> LineaTiempoCoreAsync(string macAddress, DateTime fecha)
    {
        var (inicioDia, finDia) = RangoDiaPeru(fecha);

        var registros = await _context.TelemetryRecords
            .AsNoTracking()
            .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia)
            .OrderBy(t => t.DeviceTimestamp)
            .Select(t => new { t.ProcessName, t.DeviceTimestamp })
            .ToListAsync();

        if (!registros.Any()) return new List<TimelineSegmentDto>();

        int total = registros.Count;
        var segments = new List<TimelineSegmentDto>();

        string currentProc = registros[0].ProcessName;
        DateTime currentStart = registros[0].DeviceTimestamp;
        int currentCount = 0;

        TimelineSegmentDto CrearSegmento() => new TimelineSegmentDto
        {
            ProcessName = currentProc,
            Label = currentProc == "idle.exe" ? "Inactividad" : currentProc,
            Percentage = Math.Round(((double)currentCount / total) * 100, 2),
            StartTime = AHoraPeru(currentStart).ToString("HH:mm")
        };

        for (int i = 0; i < total; i++)
        {
            if (registros[i].ProcessName == currentProc)
            {
                currentCount++;
            }
            else
            {
                segments.Add(CrearSegmento());
                currentProc = registros[i].ProcessName;
                currentStart = registros[i].DeviceTimestamp;
                currentCount = 1;
            }

            if (i == total - 1)
            {
                segments.Add(CrearSegmento());
            }
        }

        return segments;
    }

    public Task<List<HourlySwitchDto>> ObtenerTendenciaCambiosAsync(string macAddress, DateTime fecha)
        => ConCache(nameof(ObtenerTendenciaCambiosAsync), macAddress, fecha, async () =>
        {
            var (inicioDia, finDia) = RangoDiaPeru(fecha);

            var registros = await _context.TelemetryRecords
                .AsNoTracking()
                .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia && t.ProcessName != "idle.exe")
                .OrderBy(t => t.DeviceTimestamp)
                .Select(t => new { t.DeviceTimestamp, t.ProcessName })
                .ToListAsync();

            var hourlyDict = new Dictionary<string, int>();
            for (int h = 8; h <= 18; h++)
            {
                hourlyDict[$"{h:D2}:00"] = 0;
            }

            string? lastProc = null;
            foreach (var r in registros)
            {
                if (lastProc != null && r.ProcessName != lastProc)
                {
                    string hourKey = AHoraPeru(r.DeviceTimestamp).ToString("HH:00");
                    if (hourlyDict.ContainsKey(hourKey))
                        hourlyDict[hourKey]++;
                    else
                        hourlyDict[hourKey] = 1;
                }
                lastProc = r.ProcessName;
            }

            return hourlyDict
                .OrderBy(k => k.Key)
                .Select(k => new HourlySwitchDto { Time = k.Key, Switches = k.Value })
                .ToList();
        });

    public Task<List<TelemetryLogDto>> ObtenerRegistrosRecientesAsync(string macAddress, DateTime fecha, int limite = 50)
        => ConCache(nameof(ObtenerRegistrosRecientesAsync), macAddress, fecha, async () =>
        {
            var (inicioDia, finDia) = RangoDiaPeru(fecha);

            var registros = await _context.TelemetryRecords
                .AsNoTracking()
                .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia)
                .OrderByDescending(t => t.DeviceTimestamp)
                .Take(limite)
                .ToListAsync();

            return registros.Select(r => new TelemetryLogDto
            {
                Time = AHoraPeru(r.DeviceTimestamp).ToString("HH:mm:ss"),
                Process = r.ProcessName,
                Window = string.IsNullOrWhiteSpace(r.WindowTitle) ? "—" : r.WindowTitle,
                Color = r.EvaluatedColor.ToString().ToUpperInvariant(),
                Level = (int)r.EvaluatedLevel,
                Cpu = $"{Math.Round(r.CpuPercentage, 1)}%",
                Ram = $"{Math.Round(r.RamUsageMb / 1024.0, 1)} GB",
                Idle = $"{r.IdleSeconds}s",
                BackgroundWindows = r.BackgroundWindows != null
                    ? r.BackgroundWindows.Select(bw => bw.ProcessName).Distinct().ToList()
                    : new List<string>()
            }).ToList();
        }, extra: limite.ToString());

    public Task<object> ObtenerBackgroundStatsAsync(string macAddress, DateTime fecha)
        => ConCache(nameof(ObtenerBackgroundStatsAsync), macAddress, fecha, () => BackgroundStatsCoreAsync(macAddress, fecha));

    private async Task<object> BackgroundStatsCoreAsync(string macAddress, DateTime fecha)
    {
        var (inicioDia, finDia) = RangoDiaPeru(fecha);

        var baseQuery = _context.TelemetryRecords
            .AsNoTracking()
            .Where(t => t.WorkstationId == macAddress && t.DeviceTimestamp >= inicioDia && t.DeviceTimestamp <= finDia && t.ProcessName != "idle.exe");

        var muestras = await baseQuery
            .Where(t => t.Id % MuestreoBackground == 0)
            .Select(t => t.BackgroundWindows)
            .ToListAsync();

        var ultimoBg = await baseQuery
            .OrderByDescending(t => t.DeviceTimestamp)
            .Select(t => t.BackgroundWindows)
            .FirstOrDefaultAsync();

        var distribucion = new Dictionary<string, int>();
        var appsAbiertasHistorico = new HashSet<string>();
        int totalVentanas = 0;

        foreach (var bgList in muestras)
        {
            if (bgList != null)
            {
                foreach (var bw in bgList)
                {
                    string tituloLimpio = string.IsNullOrWhiteSpace(bw.Titulo) ? "Sin Título" : bw.Titulo;
                    string nombreCompleto = $"{tituloLimpio} ({bw.ProcessName})";

                    if (distribucion.ContainsKey(nombreCompleto)) distribucion[nombreCompleto]++;
                    else distribucion[nombreCompleto] = 1;

                    appsAbiertasHistorico.Add(bw.ProcessName);
                    totalVentanas++;
                }
            }
        }

        var appsActuales = ultimoBg?.Select(b => b.ProcessName).ToHashSet() ?? new HashSet<string>();
        appsAbiertasHistorico.UnionWith(appsActuales);

        var tags = appsAbiertasHistorico.Select(app => new
        {
            Name = app,
            IsOpen = appsActuales.Contains(app)
        }).OrderByDescending(t => t.IsOpen).ToList();

        var chartData = distribucion.Select(kv => new
        {
            Name = kv.Key,
            Percentage = totalVentanas > 0 ? Math.Round(((double)kv.Value / totalVentanas) * 100, 1) : 0
        }).OrderByDescending(x => x.Percentage).ToList();

        return new { Tags = tags, Chart = chartData };
    }
}
