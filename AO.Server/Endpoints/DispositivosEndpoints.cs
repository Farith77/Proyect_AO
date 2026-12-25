using System;
using System.Linq;
using System.Security.Cryptography;
using AO.Server.Auth;
using AO.Server.Data;
using AO.Server.DTOs.Regulation;
using AO.Server.Entities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AO.Server.Endpoints;

public static class DispositivosEndpoints
{
    private const string PairingAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static RouteGroupBuilder MapDispositivosEndpoints(this RouteGroupBuilder group)
    {
        // Por defecto requiere JWT; los endpoints del agente (/pair/request y /pair/poll) son anónimos.
        group.RequireJwt();

        // 1. GET /api/dispositivos (solo dispositivos del hogar del tutor autenticado)
        group.MapGet("/", async (HttpContext httpContext, TelemetryDbContext db) =>
        {
            var auth = (AuthUserContext)httpContext.Items["AuthUser"]!;
            var user = await db.UserAccounts.AsNoTracking().FirstOrDefaultAsync(u => u.Id == auth.UserId);
            if (user == null) return Results.Unauthorized();
            if (user.FamilyId == null)
            {
                return Results.Ok(Array.Empty<object>());
            }

            var workstations = await db.Workstations
                .AsNoTracking()
                .Where(w => w.FamilyId == user.FamilyId)
                .Select(w => new
                {
                    w.MacAddress,
                    w.Hostname,
                    w.RolAsignado,
                    w.LinkedByTutor,
                    w.LinkedAtUtc,
                    IsPaired = !string.IsNullOrEmpty(w.DeviceToken)
                })
                .ToListAsync();

            return Results.Ok(workstations);
        });

        // 2. POST /api/dispositivos/pair/request (Agente sin vincular solicita código temporal)
        group.MapPost("/pair/request", async (DevicePairRequestDto dto, TelemetryDbContext db) =>
        {
            string mac = (dto.MacAddress ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(mac))
            {
                return Results.BadRequest(new { message = "La dirección MAC es obligatoria." });
            }

            string hostname = string.IsNullOrWhiteSpace(dto.Hostname) ? "PC Estudiante" : dto.Hostname.Trim();
            DateTime now = DateTime.UtcNow;

            // Reutilizar código pendiente si aún no expiró
            var existingPending = await db.DevicePairings
                .FirstOrDefaultAsync(p => p.MacAddress == mac && p.Status == "pending" && p.ExpiresAtUtc > now);

            if (existingPending != null)
            {
                return Results.Ok(new
                {
                    code = existingPending.PairingCode,
                    expires_at_utc = existingPending.ExpiresAtUtc,
                    poll_interval_seconds = 3
                });
            }

            string code = await GenerateUniquePairingCodeAsync(db);
            var pairing = new DevicePairingEntity
            {
                PairingCode = code,
                MacAddress = mac,
                Hostname = hostname,
                Status = "pending",
                CreatedAtUtc = now,
                ExpiresAtUtc = now.AddMinutes(10)
            };

            db.DevicePairings.Add(pairing);
            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                code = pairing.PairingCode,
                expires_at_utc = pairing.ExpiresAtUtc,
                poll_interval_seconds = 3
            });
        }).AllowAnonymousAccess();

        // 3. GET /api/dispositivos/pair/poll (Agente consulta si el Tutor ya aprobó el código)
        group.MapGet("/pair/poll", async (
            [FromQuery] string code,
            [FromQuery] string macAddress,
            TelemetryDbContext db) =>
        {
            string normalizedCode = NormalizePairingCode(code);
            string mac = (macAddress ?? string.Empty).Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(normalizedCode) || string.IsNullOrWhiteSpace(mac))
            {
                return Results.BadRequest(new { message = "El código y la dirección MAC son obligatorios." });
            }

            var pairing = await db.DevicePairings
                .FirstOrDefaultAsync(p => p.PairingCode == normalizedCode && p.MacAddress == mac);

            if (pairing == null)
            {
                return Results.NotFound(new { status = "not_found", message = "Código de vinculación no encontrado." });
            }

            if (pairing.Status == "pending" && pairing.ExpiresAtUtc <= DateTime.UtcNow)
            {
                pairing.Status = "expired";
                await db.SaveChangesAsync();
                return Results.Ok(new { status = "expired" });
            }

            if (pairing.Status == "approved" && !string.IsNullOrWhiteSpace(pairing.IssuedDeviceToken))
            {
                return Results.Ok(new
                {
                    status = "approved",
                    device_token = pairing.IssuedDeviceToken,
                    student_profile = pairing.StudentProfile ?? "Estudiante",
                    mac_address = pairing.MacAddress
                });
            }

            return Results.Ok(new { status = pairing.Status });
        }).AllowAnonymousAccess();

        // 4. POST /api/dispositivos/pair/approve (Tutor aprueba código desde PC o celular)
        group.MapPost("/pair/approve", async (
            DevicePairApproveDto dto,
            HttpContext httpContext,
            TelemetryDbContext db) =>
        {
            string normalizedCode = NormalizePairingCode(dto.Code);
            string profile = (dto.StudentProfile ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(normalizedCode))
            {
                return Results.BadRequest(new { message = "Ingresa el código mostrado en la computadora." });
            }

            if (string.IsNullOrWhiteSpace(profile))
            {
                return Results.BadRequest(new { message = "Asigna un nombre de estudiante o perfil." });
            }

            var authUser = httpContext.Items["AuthUser"] as AuthUserContext;
            if (authUser == null) return Results.Unauthorized();

            var tutor = await db.UserAccounts.FirstOrDefaultAsync(u => u.Id == authUser.UserId);
            if (tutor == null) return Results.Unauthorized();

            var pairing = await db.DevicePairings
                .FirstOrDefaultAsync(p => p.PairingCode == normalizedCode);

            if (pairing == null)
            {
                return Results.NotFound(new { message = "El código ingresado no existe. Verifica que esté bien escrito." });
            }

            if (pairing.Status == "approved")
            {
                return Results.Conflict(new { message = "Este código ya fue utilizado para vincular una computadora." });
            }

            if (pairing.ExpiresAtUtc <= DateTime.UtcNow)
            {
                pairing.Status = "expired";
                await db.SaveChangesAsync();
                return Results.BadRequest(new { message = "El código expiró. Genera uno nuevo en la computadora." });
            }

            // Primera vinculación del tutor: crear hogar (modelo Household). No se crea al registrarse.
            if (tutor.FamilyId == null)
            {
                var family = new FamilyEntity
                {
                    Name = "Mi familia",
                    AdminTutorId = tutor.Id,
                    CreatedAtUtc = DateTime.UtcNow
                };
                db.Families.Add(family);
                await db.SaveChangesAsync();

                tutor.FamilyId = family.Id;
                tutor.FamilyRole = "AdminTutor";
                await AppDbContext.CloneGlobalCatalogToFamilyAsync(db, family.Id);
            }

            string deviceToken = GenerateSecureDeviceToken();
            DateTime now = DateTime.UtcNow;

            pairing.Status = "approved";
            pairing.StudentProfile = profile;
            pairing.ApprovedByTutor = tutor.Username;
            pairing.IssuedDeviceToken = deviceToken;
            pairing.ApprovedAtUtc = now;

            var workstation = await db.Workstations
                .FirstOrDefaultAsync(w => w.MacAddress == pairing.MacAddress);

            if (workstation == null)
            {
                workstation = new Workstation
                {
                    MacAddress = pairing.MacAddress,
                    Hostname = string.IsNullOrWhiteSpace(pairing.Hostname) ? "PC Estudiante" : pairing.Hostname,
                    RolAsignado = profile,
                    DeviceToken = deviceToken,
                    LinkedByTutor = tutor.Username,
                    LinkedAtUtc = now,
                    FamilyId = tutor.FamilyId
                };
                db.Workstations.Add(workstation);
            }
            else
            {
                // Si el dispositivo ya pertenece a otra familia, no permitir secuestro.
                if (workstation.FamilyId != null && workstation.FamilyId != tutor.FamilyId)
                {
                    return Results.Conflict(new { message = "Este dispositivo ya está vinculado a otro hogar." });
                }

                workstation.Hostname = string.IsNullOrWhiteSpace(pairing.Hostname) ? workstation.Hostname : pairing.Hostname;
                workstation.RolAsignado = profile;
                workstation.DeviceToken = deviceToken;
                workstation.LinkedByTutor = tutor.Username;
                workstation.LinkedAtUtc = now;
                workstation.FamilyId = tutor.FamilyId;
            }

            await db.SaveChangesAsync();

            return Results.Ok(new
            {
                message = "Computadora vinculada correctamente.",
                macAddress = workstation.MacAddress,
                hostname = workstation.Hostname,
                rolAsignado = workstation.RolAsignado,
                linkedByTutor = workstation.LinkedByTutor,
                linkedAtUtc = workstation.LinkedAtUtc
            });
        }).RequireJwt("Tutor");

        return group;
    }

    private static string NormalizePairingCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string cleaned = new string(raw.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (cleaned.Length == 6)
        {
            return $"{cleaned[..4]}-{cleaned[4..]}";
        }
        return raw.Trim().ToUpperInvariant();
    }

    private static async Task<string> GenerateUniquePairingCodeAsync(TelemetryDbContext db)
    {
        char[] chars = new char[7];
        chars[4] = '-';
        for (int attempt = 0; attempt < 25; attempt++)
        {
            for (int i = 0; i < 6; i++)
            {
                int targetIndex = i < 4 ? i : i + 1;
                chars[targetIndex] = PairingAlphabet[RandomNumberGenerator.GetInt32(PairingAlphabet.Length)];
            }
            string candidate = new string(chars);
            bool exists = await db.DevicePairings.AnyAsync(p => p.PairingCode == candidate);
            if (!exists) return candidate;
        }
        throw new InvalidOperationException("No se pudo generar un código de vinculación único.");
    }

    private static string GenerateSecureDeviceToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return $"ao_dev_{Convert.ToHexString(bytes).ToLowerInvariant()}";
    }
}
