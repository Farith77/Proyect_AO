using System.Linq;
using AO.Server.Auth;
using AO.Server.Data;
using AO.Server.DTOs.Regulation;
using AO.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AO.Server.Endpoints;

public static class GrayZoneEndpoints
{
    public static RouteGroupBuilder MapGrayZoneEndpoints(this RouteGroupBuilder group)
    {
        // Solo Tutor puede revisar/clasificar la Zona Gris.
        group.RequireJwt("Tutor");

        // 1. GET /api/grayzone (RF-12: Lista recursos bajo Fallback YELLOW ordenados por tiempo de uso acumulado)
        group.MapGet("/", async (
            [FromQuery] string? macAddress,
            [FromQuery] bool includeResolved,
            HttpContext httpContext,
            TelemetryDbContext db) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var user = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user?.FamilyId == null) return Results.Ok(Array.Empty<object>());

            var familyMacs = db.Workstations.AsNoTracking()
                .Where(w => w.FamilyId == user.FamilyId)
                .Select(w => w.MacAddress);

            var query = db.UnknownResources.AsNoTracking()
                .Where(u => familyMacs.Contains(u.WorkstationId));

            if (!string.IsNullOrWhiteSpace(macAddress))
            {
                query = query.Where(u => u.WorkstationId == macAddress);
            }

            if (!includeResolved)
            {
                query = query.Where(u => !u.IsResolved);
            }

            var items = await query
                .OrderByDescending(u => u.TotalSecondsUsed)
                .ThenByDescending(u => u.LastSeenUtc)
                .Take(100)
                .ToListAsync();

            return Results.Ok(items);
        });

        // 2. POST /api/grayzone/{id}/classify (RF-12: Catalogación y entrenamiento Naive Bayes en 1 clic)
        group.MapPost("/{id:int}/classify", async (
            int id,
            GrayZoneClassifyRequestDto request,
            HttpContext httpContext,
            TelemetryDbContext db,
            PolicySyncService syncService) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var user = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user?.FamilyId == null) return Results.Forbid();

            var resource = await db.UnknownResources.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
            if (resource == null) return Results.NotFound("No se encontró el recurso en la Zona Gris.");
            bool owns = await db.Workstations.AsNoTracking().AnyAsync(w => w.MacAddress == resource.WorkstationId && w.FamilyId == user.FamilyId);
            if (!owns) return Results.Forbid();

            var resolved = await syncService.ClassifyGrayZoneResourceAsync(id, request, user.FamilyId);
            if (resolved == null)
            {
                return Results.NotFound("No se encontró el recurso en la Zona Gris.");
            }

            return Results.Ok(new
            {
                Mensaje = "Recurso catalogado y sincronizado en tiempo real con los agentes",
                Resource = resolved
            });
        });

        // 3. DELETE /api/grayzone/{id} (Descartar elemento de la bandeja)
        group.MapDelete("/{id:int}", async (int id, HttpContext httpContext, TelemetryDbContext db) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var user = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user?.FamilyId == null) return Results.Forbid();

            var entity = await db.UnknownResources.FirstOrDefaultAsync(u => u.Id == id);
            if (entity == null) return Results.NotFound();

            bool owns = await db.Workstations.AsNoTracking().AnyAsync(w => w.MacAddress == entity.WorkstationId && w.FamilyId == user.FamilyId);
            if (!owns) return Results.Forbid();

            db.UnknownResources.Remove(entity);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        return group;
    }
}
