using AO.Server.DTOs.Regulation;
using AO.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace AO.Server.Endpoints;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder group)
    {
        // POST /api/auth/login (RF-13: Tutor / Estudiante)
        group.MapPost("/login", async (LoginRequestDto request, AuthService authService) =>
        {
            AuthResponseDto? auth = await authService.AuthenticateAsync(request);
            if (auth == null)
            {
                return Results.Unauthorized();
            }

            return Results.Ok(auth);
        });

        // POST /api/auth/register (registro con correo + contraseña: crea cuenta Tutor e inicia sesión)
        group.MapPost("/register", async (RegisterRequestDto request, AuthService authService) =>
        {
            var (auth, error) = await authService.RegisterAsync(request);
            if (error != null)
            {
                return Results.BadRequest(new { message = error });
            }

            return Results.Ok(auth);
        });

        // POST /api/auth/google (login/registro con Google ID token)
        group.MapPost("/google", async (GoogleLoginRequestDto request, AuthService authService) =>
        {
            var (auth, error) = await authService.AuthenticateGoogleAsync(request);
            if (error != null)
            {
                return Results.Json(new { message = error }, statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(auth);
        });

        // GET /api/auth/me
        group.MapGet("/me", (HttpContext httpContext, AuthService authService) =>
        {
            string? authHeader = httpContext.Request.Headers.Authorization;
            var (isValid, username, role, displayName) = authService.ValidateJwtToken(authHeader);

            if (!isValid)
            {
                return Results.Unauthorized();
            }

            return Results.Ok(new
            {
                username,
                role,
                displayName
            });
        });

        return group;
    }
}
