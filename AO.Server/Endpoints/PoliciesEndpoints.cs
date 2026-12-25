using System;
using System.Linq;
using AO.Core.Models;
using AO.Core.Policies;
using AO.Server.Auth;
using AO.Server.Data;
using AO.Server.DTOs.Regulation;
using AO.Server.Entities;
using AO.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AO.Server.Endpoints;

public static class PoliciesEndpoints
{
    public static RouteGroupBuilder MapPoliciesEndpoints(this RouteGroupBuilder group)
    {
        // Solo Tutor puede administrar políticas. /sync queda accesible para el agente (sin JWT).
        group.RequireJwt("Tutor");

        // 1. GET /api/policies/sync (Descarga unificada para AO.Agent - RF-10)
        group.MapGet("/sync", async ([FromQuery] string? macAddress, PolicySyncService syncService) =>
        {
            return Results.Ok(await syncService.BuildSyncPackageForWorkstationAsync(macAddress));
        }).AllowAnonymousAccess();

        // 2. GET /api/policies (Listado por hogar del tutor)
        group.MapGet("/", async ([FromQuery] ListColor? color, HttpContext httpContext, TelemetryDbContext db) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null) return Results.Ok(Array.Empty<PolicyRuleEntity>());

            var query = db.PolicyRules.AsNoTracking().Where(r => r.FamilyId == user.FamilyId);
            if (color.HasValue)
            {
                query = query.Where(r => r.Color == color.Value);
            }

            var list = await query
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Id)
                .ToListAsync();

            return Results.Ok(list);
        });

        // 3. POST /api/policies
        group.MapPost("/", async (PolicyRuleUpsertDto dto, HttpContext httpContext, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null) return Results.BadRequest(new { message = "Primero vincula una PC para crear tu hogar." });

            var entity = new PolicyRuleEntity
            {
                Color = dto.Color,
                Scope = dto.Scope,
                ProcessName = PolicyEvaluator.NormalizeProcessName(dto.ProcessName),
                Pattern = dto.Pattern?.Trim(),
                Priority = dto.Priority,
                IsEnabled = dto.IsEnabled,
                Description = dto.Description?.Trim(),
                UpdatedAtUtc = DateTime.UtcNow,
                FamilyId = user.FamilyId
            };

            db.PolicyRules.Add(entity);
            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.Created($"/api/policies/{entity.Id}", entity);
        });

        // 4. PUT /api/policies/{id}
        group.MapPut("/{id:int}", async (int id, PolicyRuleUpsertDto dto, HttpContext httpContext, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null) return Results.Forbid();

            var entity = await db.PolicyRules.FirstOrDefaultAsync(r => r.Id == id && r.FamilyId == user.FamilyId);
            if (entity == null) return Results.NotFound();

            entity.Color = dto.Color;
            entity.Scope = dto.Scope;
            entity.ProcessName = PolicyEvaluator.NormalizeProcessName(dto.ProcessName);
            entity.Pattern = dto.Pattern?.Trim();
            entity.Priority = dto.Priority;
            entity.IsEnabled = dto.IsEnabled;
            entity.Description = dto.Description?.Trim();
            entity.UpdatedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.Ok(entity);
        });

        // 5. DELETE /api/policies/{id}
        group.MapDelete("/{id:int}", async (int id, HttpContext httpContext, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null) return Results.Forbid();

            var entity = await db.PolicyRules.FirstOrDefaultAsync(r => r.Id == id && r.FamilyId == user.FamilyId);
            if (entity == null) return Results.NotFound();

            db.PolicyRules.Remove(entity);
            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.NoContent();
        });

        // 6. GET /api/policies/tokens
        group.MapGet("/tokens", async (HttpContext httpContext, TelemetryDbContext db) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null) return Results.Ok(Array.Empty<LexicalTokenEntity>());

            var tokens = await db.LexicalTokens
                .AsNoTracking()
                .Where(t => t.FamilyId == user.FamilyId)
                .OrderByDescending(t => t.WhiteCount + t.BlackCount + t.RedCount)
                .ToListAsync();
            return Results.Ok(tokens);
        });

        // 7. POST /api/policies/tokens
        group.MapPost("/tokens", async (LexicalTokenUpsertDto dto, HttpContext httpContext, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null) return Results.BadRequest(new { message = "Primero vincula una PC para crear tu hogar." });

            string normalized = NaiveBayesLexicalClassifier.NormalizeText(dto.Token, stripSuffixes: false);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return Results.BadRequest("El token o N-grama no es válido.");
            }

            int wordCount = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            var existing = await db.LexicalTokens.FirstOrDefaultAsync(t => t.Token == normalized && t.FamilyId == user.FamilyId);

            if (existing == null)
            {
                existing = new LexicalTokenEntity
                {
                    Token = normalized,
                    WordCount = wordCount,
                    WhiteCount = Math.Max(0, dto.WhiteCount),
                    BlackCount = Math.Max(0, dto.BlackCount),
                    RedCount = Math.Max(0, dto.RedCount),
                    UpdatedAtUtc = DateTime.UtcNow,
                    FamilyId = user.FamilyId
                };
                db.LexicalTokens.Add(existing);
            }
            else
            {
                existing.WordCount = wordCount;
                existing.WhiteCount = Math.Max(0, dto.WhiteCount);
                existing.BlackCount = Math.Max(0, dto.BlackCount);
                existing.RedCount = Math.Max(0, dto.RedCount);
                existing.UpdatedAtUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.Ok(existing);
        });

        // 8. DELETE /api/policies/tokens/{id}
        group.MapDelete("/tokens/{id:int}", async (int id, HttpContext httpContext, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null) return Results.Forbid();

            var entity = await db.LexicalTokens.FirstOrDefaultAsync(t => t.Id == id && t.FamilyId == user.FamilyId);
            if (entity == null) return Results.NotFound();

            db.LexicalTokens.Remove(entity);
            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.NoContent();
        });

        // 9. POST /api/policies/simulate
        group.MapPost("/simulate", async (PolicySimulationRequestDto request, HttpContext httpContext, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var user = await GetCurrentUserAsync(httpContext, db);
            return Results.Ok(await syncService.SimulateEvaluationAsync(request, user?.FamilyId));
        });

        return group;
    }

    private static async Task<UserAccountEntity?> GetCurrentUserAsync(HttpContext httpContext, TelemetryDbContext db)
    {
        var auth = httpContext.Items["AuthUser"] as AuthUserContext;
        if (auth == null || auth.UserId <= 0) return null;
        return await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
    }
}
