using System;
using System.Linq;
using System.Security.Cryptography;
using AO.Server.Auth;
using AO.Server.Data;
using AO.Server.DTOs.Regulation;
using AO.Server.Entities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AO.Server.Endpoints;

public static class FamilyEndpoints
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static RouteGroupBuilder MapFamilyEndpoints(this RouteGroupBuilder group)
    {
        group.RequireJwt("Tutor");

        group.MapGet("/me", async (HttpContext httpContext, TelemetryDbContext db) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var user = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user == null) return Results.Unauthorized();

            if (user.FamilyId == null)
            {
                return Results.Ok(new
                {
                    hasFamily = false,
                    familyId = (int?)null,
                    familyName = (string?)null,
                    familyRole = (string?)null,
                    canManageMembers = false,
                    members = Array.Empty<FamilyMemberDto>()
                });
            }

            var family = await db.Families.AsNoTracking().FirstOrDefaultAsync(f => f.Id == user.FamilyId);
            var members = await db.UserAccounts.AsNoTracking()
                .Where(u => u.FamilyId == user.FamilyId)
                .OrderByDescending(u => u.FamilyRole == "AdminTutor")
                .ThenBy(u => u.DisplayName)
                .Select(u => new FamilyMemberDto(u.Id, u.Username, u.DisplayName, u.Email, u.FamilyRole, u.Id == auth.UserId))
                .ToListAsync();

            return Results.Ok(new
            {
                hasFamily = true,
                familyId = user.FamilyId,
                familyName = family?.Name ?? "Mi familia",
                familyRole = user.FamilyRole,
                canManageMembers = user.FamilyRole == "AdminTutor",
                members
            });
        });

        group.MapPost("/invite", async (HttpContext httpContext, TelemetryDbContext db) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var user = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null || user.FamilyRole != "AdminTutor")
            {
                return Results.Json(new { message = "Solo el tutor administrador puede generar códigos de invitación." }, statusCode: StatusCodes.Status403Forbidden);
            }

            DateTime now = DateTime.UtcNow;
            var existing = await db.FamilyInvites
                .FirstOrDefaultAsync(i => i.FamilyId == user.FamilyId && i.Status == "pending" && i.ExpiresAtUtc > now);
            if (existing != null)
            {
                return Results.Ok(new FamilyInviteCreateResponseDto(existing.Code, existing.ExpiresAtUtc));
            }

            string code = await GenerateUniqueCodeAsync(db);
            var invite = new FamilyInviteEntity
            {
                Code = code,
                FamilyId = user.FamilyId.Value,
                CreatedByUserId = user.Id,
                Status = "pending",
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddMinutes(15)
            };
            db.FamilyInvites.Add(invite);
            await db.SaveChangesAsync();
            return Results.Ok(new FamilyInviteCreateResponseDto(invite.Code, invite.ExpiresAtUtc));
        });

        group.MapPost("/join", async (FamilyJoinRequestDto dto, HttpContext httpContext, TelemetryDbContext db) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var user = await db.UserAccounts.FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user == null) return Results.Unauthorized();

            if (user.FamilyId != null)
            {
                return Results.Conflict(new { message = "Ya perteneces a una familia." });
            }

            bool hasLinkedDevice = await db.Workstations.AnyAsync(w => w.LinkedByTutor == user.Username);
            if (hasLinkedDevice)
            {
                return Results.Conflict(new { message = "Ya tienes dispositivos vinculados. Solo puedes unirte si aún no tienes familia." });
            }

            string code = NormalizeCode(dto.Code);
            if (string.IsNullOrWhiteSpace(code))
            {
                return Results.BadRequest(new { message = "Ingresa un código de invitación válido." });
            }

            var invite = await db.FamilyInvites.FirstOrDefaultAsync(i => i.Code == code);
            if (invite == null)
            {
                return Results.NotFound(new { message = "El código de invitación no existe." });
            }

            if (invite.Status == "used")
            {
                return Results.Conflict(new { message = "Este código ya fue utilizado." });
            }

            if (invite.ExpiresAtUtc <= DateTime.UtcNow)
            {
                invite.Status = "expired";
                await db.SaveChangesAsync();
                return Results.BadRequest(new { message = "El código de invitación expiró. Pide uno nuevo al administrador." });
            }

            invite.Status = "used";
            invite.UsedByUserId = user.Id;
            invite.UsedAtUtc = DateTime.UtcNow;

            user.FamilyId = invite.FamilyId;
            user.FamilyRole = "CoTutor";

            await db.SaveChangesAsync();
            return Results.Ok(new { message = "Te uniste a la familia correctamente.", familyId = invite.FamilyId });
        });

        group.MapDelete("/members/{id:int}", async (int id, HttpContext httpContext, TelemetryDbContext db) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var admin = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (admin == null) return Results.Unauthorized();
            if (admin.FamilyId == null || admin.FamilyRole != "AdminTutor")
            {
                return Results.Json(new { message = "Solo el tutor administrador puede quitar miembros." }, statusCode: StatusCodes.Status403Forbidden);
            }

            if (id == admin.Id)
            {
                return Results.BadRequest(new { message = "El administrador no puede quitarse a sí mismo." });
            }

            var member = await db.UserAccounts.FirstOrDefaultAsync(u => u.Id == id && u.FamilyId == admin.FamilyId);
            if (member == null) return Results.NotFound(new { message = "Miembro no encontrado en tu familia." });

            member.FamilyId = null;
            member.FamilyRole = null;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        return group;
    }

    private static string NormalizeCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string cleaned = new string(raw.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (cleaned.Length == 6) return $"{cleaned[..4]}-{cleaned[4..]}";
        return raw.Trim().ToUpperInvariant();
    }

    private static async Task<string> GenerateUniqueCodeAsync(TelemetryDbContext db)
    {
        char[] chars = new char[7];
        chars[4] = '-';
        for (int attempt = 0; attempt < 25; attempt++)
        {
            for (int i = 0; i < 6; i++)
            {
                int targetIndex = i < 4 ? i : i + 1;
                chars[targetIndex] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            }
            string candidate = new string(chars);
            bool exists = await db.FamilyInvites.AnyAsync(p => p.Code == candidate);
            if (!exists) return candidate;
        }
        throw new InvalidOperationException("No se pudo generar un código de invitación único.");
    }
}
