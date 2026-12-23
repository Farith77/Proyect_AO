using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AO.Server.DTOs.Dashboard;
using AO.Server.DTOs.Regulation;

namespace AO.Server.Services;

public interface IMetricsAnalyticsService
{
    Task<DailySummaryDto> ObtenerResumenDiarioAsync(string macAddress, DateTime fecha);

    // Gráficos de dona (Todo el día)
    Task<List<AppUsageDistributionDto>> ObtenerDistribucionUsoAppsAsync(string macAddress, DateTime fecha);
    Task<List<AppUsageDistributionDto>> ObtenerDistribucionVentanasAsync(string macAddress, DateTime fecha);
    Task<List<ColorUsageDistributionDto>> ObtenerDistribucionPorColorAsync(string macAddress, DateTime fecha);

    // Línea de tiempo, Curva de cambios y Curva histórica de saldo/deuda de la Billetera
    Task<List<TimelineSegmentDto>> ObtenerLineaTiempoDiaAsync(string macAddress, DateTime fecha);
    Task<List<HourlySwitchDto>> ObtenerTendenciaCambiosAsync(string macAddress, DateTime fecha);
    Task<List<WalletHistoryPointDto>> ObtenerHistorialBilleteraAsync(string macAddress, DateTime fecha, int limite = 100);

    // Tabla de registro reciente (Limitado a 50 para velocidad)
    Task<List<TelemetryLogDto>> ObtenerRegistrosRecientesAsync(string macAddress, DateTime fecha, int limite = 50);

    Task<object> ObtenerBackgroundStatsAsync(string macAddress, DateTime fecha);
}
