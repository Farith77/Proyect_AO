using System;
using System.Linq;
using AO.Core.Models;
using AO.Server.Auth;
using AO.Server.Data;
using AO.Server.DTOs.Regulation;
using AO.Server.Entities;
using AO.Server.Hubs;
using AO.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AO.Server.Endpoints;

public static class WalletEndpoints
{
    public static RouteGroupBuilder MapWalletEndpoints(this RouteGroupBuilder group)
    {
        group.RequireJwt();
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            string? mac = http.Request.RouteValues["macAddress"]?.ToString()
                ?? http.Request.Query["macAddress"].FirstOrDefault();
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
        // 1. GET /api/wallet/{macAddress} (Estado en tiempo real de saldo, deuda, tasa R, P, D_max y últimas transacciones - RF-13)
        group.MapGet("/{macAddress}", async (string macAddress, TelemetryDbContext db) =>
        {
            var state = await db.WalletStates
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.WorkstationId == macAddress);

            if (state == null)
            {
                state = new WalletStateEntity { WorkstationId = macAddress };
            }

            var recentTransactions = await db.WalletTransactions
                .AsNoTracking()
                .Where(t => t.WorkstationId == macAddress)
                .OrderByDescending(t => t.TimestampUtc)
                .Take(30)
                .ToListAsync();

            return Results.Ok(new
            {
                state,
                recentTransactions
            });
        }).RequireJwt(); // Cualquier usuario autenticado (Tutor o Estudiante) puede ver su billetera.

        // 2. PUT /api/wallet/{macAddress}/parameters (Configuración de parámetros económicos R, P, D_max por el Tutor - RF-13)
        group.MapPut("/{macAddress}/parameters", async (
            string macAddress,
            WalletParametersUpdateDto dto,
            TelemetryDbContext db,
            PolicySyncService syncService) =>
        {
            var state = await db.WalletStates.FirstOrDefaultAsync(w => w.WorkstationId == macAddress);
            if (state == null)
            {
                state = new WalletStateEntity { WorkstationId = macAddress };
                db.WalletStates.Add(state);
            }

            if (dto.DefaultDailyMinutes < 1)
            {
                return Results.BadRequest("El tiempo inicial por defecto debe ser un número entero positivo (mínimo 1 minuto).");
            }

            // RN-02: R in [0.1, 2.0] | RN-04: P >= 1.0
            state.ConversionRateR = Math.Clamp(dto.ConversionRateR, 0.1, 2.0);
            state.PenaltyFactorP = Math.Max(1.0, dto.PenaltyFactorP);
            state.MaxOverdraftSeconds = Math.Max(0.0, dto.MaxOverdraftSeconds);
            state.IsOverdraftEnabledByTutor = dto.IsOverdraftEnabledByTutor;
            state.DefaultDailyMinutes = dto.DefaultDailyMinutes;
            state.KeepAccumulatedTimeAcrossDays = dto.KeepAccumulatedTimeAcrossDays;
            state.LastUpdatedUtc = DateTime.UtcNow;

            await db.SaveChangesAsync();
            await syncService.NotifyAgentsPolicyChangedAsync();

            return Results.Ok(state);
        }).RequireJwt("Tutor");

        // 3. POST /api/wallet/{macAddress}/force-unlock (Desbloqueo remoto de emergencia vía SignalR ControlHub - RF-13)
        group.MapPost("/{macAddress}/force-unlock", async (
            string macAddress,
            ForceUnlockRequestDto request,
            TelemetryDbContext db,
            IHubContext<ControlHub> hubContext) =>
        {
            var state = await db.WalletStates.FirstOrDefaultAsync(w => w.WorkstationId == macAddress);
            if (state == null)
            {
                state = new WalletStateEntity { WorkstationId = macAddress };
                db.WalletStates.Add(state);
            }

            double granted = request.GrantedSeconds;
            string reason = string.IsNullOrWhiteSpace(request.Reason)
                ? "Desbloqueo remoto de emergencia del Tutor"
                : request.Reason.Trim();

            state.BalanceSeconds += granted;
            if (state.BalanceSeconds > 0 && state.Status == WalletStatus.Blocked)
            {
                state.Status = WalletStatus.Neutral;
            }
            state.LastUpdatedUtc = DateTime.UtcNow;

            var tx = new WalletTransactionEntity
            {
                TransactionId = Guid.NewGuid(),
                WorkstationId = macAddress,
                TimestampUtc = DateTime.UtcNow,
                Type = TransactionType.RemoteTutorAdjustment,
                DeltaSeconds = granted,
                BalanceAfterSeconds = state.BalanceSeconds,
                ProcessName = "AO.Server (Tutor)",
                WindowTitle = reason,
                AppliedColor = ListColor.White,
                AppliedLevel = EvaluationLevel.Level3_ExactAnchor
            };

            db.WalletTransactions.Add(tx);
            await db.SaveChangesAsync();

            // Enviar comando en tiempo real al agente por SignalR
            await hubContext.Clients
                .Group(ControlHub.GetWorkstationGroup(macAddress))
                .SendAsync("ForceUnlock", granted, reason);

            return Results.Ok(new
            {
                Mensaje = "Desbloqueo remoto enviado exitosamente vía SignalR ControlHub",
                NewBalanceSeconds = state.BalanceSeconds,
                TransactionId = tx.TransactionId
            });
        }).RequireJwt("Tutor");

        return group;
    }
}
