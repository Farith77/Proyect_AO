using System;
using System.Linq;
using System.Threading.Tasks;
using AO.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AO.Server.Auth;

public sealed class RequireRoleFilter : IEndpointFilter
{
    private readonly string? _requiredRole;

    public RequireRoleFilter(string? requiredRole = null)
    {
        _requiredRole = requiredRole;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        // Allow explicit anonymous endpoints (e.g. agent sync).
        Endpoint? endpoint = context.HttpContext.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<IAllowAnonymous>() != null)
        {
            return await next(context);
        }

        AuthService authService = context.HttpContext.RequestServices.GetRequiredService<AuthService>();
        string? authHeader = context.HttpContext.Request.Headers.Authorization;
        var (isValid, userId, username, role, displayName) = authService.ValidateJwtToken(authHeader);

        if (!isValid)
        {
            return Results.Unauthorized();
        }

        if (!string.IsNullOrWhiteSpace(_requiredRole) &&
            !string.Equals(role, _requiredRole, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Json(new { message = "No tienes permisos para realizar esta acción." }, statusCode: StatusCodes.Status403Forbidden);
        }

        context.HttpContext.Items["AuthUser"] = new AuthUserContext(userId, username, role, displayName);
        return await next(context);
    }
}

public sealed record AuthUserContext(int UserId, string Username, string Role, string DisplayName);

public static class AuthEndpointExtensions
{
    public static RouteGroupBuilder RequireJwt(this RouteGroupBuilder group, string? role = null)
    {
        group.AddEndpointFilter(new RequireRoleFilter(role));
        return group;
    }

    public static RouteHandlerBuilder RequireJwt(this RouteHandlerBuilder builder, string? role = null)
    {
        builder.AddEndpointFilter(new RequireRoleFilter(role));
        return builder;
    }

    public static RouteHandlerBuilder AllowAnonymousAccess(this RouteHandlerBuilder builder)
    {
        builder.WithMetadata(new AllowAnonymousMarker());
        return builder;
    }

    private sealed class AllowAnonymousMarker : IAllowAnonymous { }
}
