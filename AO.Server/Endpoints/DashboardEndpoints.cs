using System;
using System.Linq;
using AO.Server.Auth;
using AO.Server.Data;
using AO.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AO.Server.Endpoints;

public static class DashboardEndpoints
{
    public static RouteGroupBuilder MapDashboardEndpoints(this RouteGroupBuilder group)
    {
        group.RequireJwt();
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            string? mac = http.Request.Query["macAddress"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(mac)) return await next(context);

            var auth = http.Items["AuthUser"] as AuthUserContext;
            if (auth == null) return Results.Unauthorized();
            var db = http.RequestServices.GetRequiredService<TelemetryDbContext>();
            var user = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user?.FamilyId == null) return Results.Json(new { message = "No perteneces a una familia." }, statusCode: StatusCodes.Status403Forbidden);

            bool owns = await db.Workstations.AsNoTracking().AnyAsync(w => w.MacAddress == mac && w.FamilyId == user.FamilyId);
            if (!owns) return Results.Json(new { message = "No tienes acceso a este dispositivo." }, statusCode: StatusCodes.Status403Forbidden);

            return await next(context);
        });

        // 1. Resumen completo del día (incluye minutos por color WHITE/YELLOW/BLACK, bloqueos RED y saldo actual)
        group.MapGet("/resumen", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerResumenDiarioAsync(macAddress, fecha));
        });

        // 2. Dona 1: Distribución por Ejecutable
        group.MapGet("/distribucion", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerDistribucionUsoAppsAsync(macAddress, fecha));
        });

        // 3. Dona 2: Distribución por Ventanas
        group.MapGet("/distribucion-ventanas", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerDistribucionVentanasAsync(macAddress, fecha));
        });

        // 4. Dona 3 (NUEVO RF-13): Distribución de tiempo por Color de Política (WHITE, YELLOW, BLACK, RED)
        group.MapGet("/colores", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerDistribucionPorColorAsync(macAddress, fecha));
        });

        // 5. Línea de tiempo del día completo
        group.MapGet("/linea-tiempo", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerLineaTiempoDiaAsync(macAddress, fecha));
        });

        // 6. Tendencia de cambios de contexto por hora
        group.MapGet("/tendencia-cambios", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerTendenciaCambiosAsync(macAddress, fecha));
        });

        // 7. Curva histórica de transacciones, saldo y deuda de la Billetera de Tiempo (NUEVO RF-13)
        group.MapGet("/wallet-history", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerHistorialBilleteraAsync(macAddress, fecha, 100));
        });

        // 8. Historial reciente (50 registros)
        group.MapGet("/registros", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerRegistrosRecientesAsync(macAddress, fecha, 50));
        });

        // 9. Estadísticas de segundo plano
        group.MapGet("/background-stats", async (
            [FromQuery] string macAddress,
            [FromQuery] DateTime fecha,
            IMetricsAnalyticsService analyticsService) =>
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return Results.BadRequest("La MAC Address es obligatoria.");
            return Results.Ok(await analyticsService.ObtenerBackgroundStatsAsync(macAddress, fecha));
        });

        return group;
    }
}
