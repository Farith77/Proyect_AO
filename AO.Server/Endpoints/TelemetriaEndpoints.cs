using System;
using AO.Server.Data;
using AO.Server.DTOs.Ingestion;
using AO.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AO.Server.Endpoints;

public static class TelemetriaEndpoints
{
    public static RouteGroupBuilder MapTelemetriaEndpoints(this RouteGroupBuilder group)
    {
        // POST /api/telemetria (RF-10: Ingesta idempotente protegida por DeviceToken cuando la PC está vinculada)
        group.MapPost("/", async (
            TelemetryBatchRequest request,
            HttpContext httpContext,
            TelemetryDbContext db,
            ITelemetryIngestionService ingestionService) =>
        {
            if (request == null || string.IsNullOrWhiteSpace(request.MacAddress))
            {
                return Results.BadRequest("El lote no contiene una dirección MAC válida.");
            }

            string normalizedMac = request.MacAddress.Trim().ToUpperInvariant();
            string? providedToken = httpContext.Request.Headers["X-Device-Token"].FirstOrDefault()?.Trim();

            var ws = await db.Workstations
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.MacAddress == normalizedMac || w.MacAddress == request.MacAddress);

            if (ws != null && !string.IsNullOrWhiteSpace(ws.DeviceToken))
            {
                if (string.IsNullOrWhiteSpace(providedToken) ||
                    !string.Equals(ws.DeviceToken, providedToken, StringComparison.Ordinal))
                {
                    return Results.Unauthorized();
                }
            }

            bool hasAnyData = (request.TelemetryData?.Count ?? 0) > 0 ||
                              (request.WalletTransactions?.Count ?? 0) > 0 ||
                              (request.UnknownResources?.Count ?? 0) > 0 ||
                              request.WalletBalanceSeconds.HasValue;

            if (!hasAnyData)
            {
                return Results.BadRequest("El lote de sincronización está vacío.");
            }

            await ingestionService.ProcesarLoteAsync(request);

            return Results.Ok(new
            {
                Mensaje = "Lote idempotente procesado exitosamente",
                RegistrosTelemetria = request.TelemetryData?.Count ?? 0,
                TransaccionesBilletera = request.WalletTransactions?.Count ?? 0,
                RecursosZonaGris = request.UnknownResources?.Count ?? 0
            });
        });

        return group;
    }
}
