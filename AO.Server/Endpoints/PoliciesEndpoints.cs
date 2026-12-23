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

        // 2. GET /api/policies (Listado general o filtrado por pestaña de color - RF-11)
        group.MapGet("/", async ([FromQuery] ListColor? color, TelemetryDbContext db) =>
        {
            var query = db.PolicyRules.AsNoTracking().AsQueryable();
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

        // 3. POST /api/policies (Crear nueva regla de política - RF-11)
        group.MapPost("/", async (PolicyRuleUpsertDto dto, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var entity = new PolicyRuleEntity
            {
                Color = dto.Color,
                Scope = dto.Scope,
                ProcessName = PolicyEvaluator.NormalizeProcessName(dto.ProcessName),
                Pattern = dto.Pattern?.Trim(),
                Priority = dto.Priority,
                IsEnabled = dto.IsEnabled,
                Description = dto.Description?.Trim(),
                UpdatedAtUtc = DateTime.UtcNow
            };

            db.PolicyRules.Add(entity);
            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.Created($"/api/policies/{entity.Id}", entity);
        });

        // 4. PUT /api/policies/{id} (Editar regla o cambiar de pestaña de color - RF-11)
        group.MapPut("/{id:int}", async (int id, PolicyRuleUpsertDto dto, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var entity = await db.PolicyRules.FirstOrDefaultAsync(r => r.Id == id);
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
        group.MapDelete("/{id:int}", async (int id, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var entity = await db.PolicyRules.FirstOrDefaultAsync(r => r.Id == id);
            if (entity == null) return Results.NotFound();

            db.PolicyRules.Remove(entity);
            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.NoContent();
        });

        // 6. GET /api/policies/tokens (Diccionario Léxico / Vocabulario Naive Bayes - RF-11)
        group.MapGet("/tokens", async (TelemetryDbContext db) =>
        {
            var tokens = await db.LexicalTokens
                .AsNoTracking()
                .OrderByDescending(t => t.WhiteCount + t.BlackCount + t.RedCount)
                .ToListAsync();
            return Results.Ok(tokens);
        });

        // 7. POST /api/policies/tokens (Crear o actualizar término/N-grama del diccionario léxico - RF-11)
        group.MapPost("/tokens", async (LexicalTokenUpsertDto dto, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            string normalized = NaiveBayesLexicalClassifier.NormalizeText(dto.Token, stripSuffixes: false);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return Results.BadRequest("El token o N-grama no es válido.");
            }

            int wordCount = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            var existing = await db.LexicalTokens.FirstOrDefaultAsync(t => t.Token == normalized);

            if (existing == null)
            {
                existing = new LexicalTokenEntity
                {
                    Token = normalized,
                    WordCount = wordCount,
                    WhiteCount = Math.Max(0, dto.WhiteCount),
                    BlackCount = Math.Max(0, dto.BlackCount),
                    RedCount = Math.Max(0, dto.RedCount),
                    UpdatedAtUtc = DateTime.UtcNow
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
        group.MapDelete("/tokens/{id:int}", async (int id, TelemetryDbContext db, PolicySyncService syncService) =>
        {
            var entity = await db.LexicalTokens.FirstOrDefaultAsync(t => t.Id == id);
            if (entity == null) return Results.NotFound();

            db.LexicalTokens.Remove(entity);
            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.NoContent();
        });

        // 9. POST /api/policies/simulate (Simulador del pipeline de 5 niveles + Naive Bayes en vivo)
        group.MapPost("/simulate", async (PolicySimulationRequestDto request, PolicySyncService syncService) =>
        {
            return Results.Ok(await syncService.SimulateEvaluationAsync(request));
        });

        return group;
    }
}
