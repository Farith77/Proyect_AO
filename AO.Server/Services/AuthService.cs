using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AO.Server.Data;
using AO.Server.DTOs.Regulation;
using AO.Server.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AO.Server.Services;

/// <summary>
/// Servicio de autenticación JWT (HS256) y control de roles Tutor / Estudiante (RF-13).
/// </summary>
public class AuthService
{
    private const string PasswordSalt = "AO_Conductual_Salt_2026";
    private static readonly HttpClient GoogleHttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly TelemetryDbContext _db;
    private readonly byte[] _jwtSecretBytes;
    private readonly string _googleClientId;
    private readonly ILogger<AuthService> _logger;

    public AuthService(TelemetryDbContext db, IConfiguration configuration, ILogger<AuthService> logger)
    {
        _db = db;
        _logger = logger;
        string? secret = configuration["JwtSettings:SecretKey"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException(
                "Falta JwtSettings__SecretKey. Configúrala como variable de entorno en Render (o en appsettings.Development.json para desarrollo local).");
        }
        _jwtSecretBytes = Encoding.UTF8.GetBytes(secret);
        _googleClientId = configuration["GoogleAuth:ClientId"]
            ?? "157187721471-vpv1s2r8eu2i5j56cr3usk9t0hk1be9e.apps.googleusercontent.com";
    }

    public async Task<AuthResponseDto?> AuthenticateAsync(LoginRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return null;
        }

        string normalizedEmail = request.Email.Trim().ToLowerInvariant();
        string hash = HashPassword(request.Password);

        // Login por correo; se mantiene compatibilidad con las cuentas semilla (tutor / estudiante).
        UserAccountEntity? account = await _db.UserAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(u =>
                ((u.Email != null && u.Email.ToLower() == normalizedEmail) || u.Username.ToLower() == normalizedEmail)
                && u.PasswordHash == hash);

        if (account == null)
        {
            return null;
        }

        return IssueToken(account);
    }

    public async Task<(AuthResponseDto? Response, string? Error)> RegisterAsync(RegisterRequestDto request)
    {
        string email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        string password = request.Password ?? string.Empty;

        if (!IsValidEmail(email))
        {
            return (null, "Ingresa un correo electrónico válido.");
        }

        if (password.Length < 6)
        {
            return (null, "La contraseña debe tener al menos 6 caracteres.");
        }

        bool exists = await _db.UserAccounts.AnyAsync(u =>
            (u.Email != null && u.Email.ToLower() == email) || u.Username.ToLower() == email);
        if (exists)
        {
            return (null, "Ese correo ya está registrado.");
        }

        string displayName = email[..email.IndexOf('@')];

        var account = new UserAccountEntity
        {
            Username = email,
            Email = email,
            PasswordHash = HashPassword(password),
            Role = "Tutor",
            DisplayName = displayName,
            CreatedAtUtc = DateTime.UtcNow
        };

        _db.UserAccounts.Add(account);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "No se pudo crear la cuenta '{Email}' en la base de datos.", email);
            if (IsDuplicateKey(ex))
            {
                return (null, "Ese correo ya está registrado.");
            }
            return (null, "No se pudo guardar la cuenta en la base de datos. Revisa la conexión y el esquema de Supabase en los logs del servidor.");
        }

        _logger.LogInformation("Cuenta creada: {Email} (Rol: {Role})", account.Email, account.Role);
        return (IssueToken(account), null);
    }

    public async Task<(AuthResponseDto? Response, string? Error)> AuthenticateGoogleAsync(GoogleLoginRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Credential))
        {
            return (null, "Credencial de Google no recibida.");
        }

        GoogleTokenInfo? info;
        try
        {
            info = await VerifyGoogleCredentialAsync(request.Credential);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error al contactar tokeninfo de Google.");
            return (null, "No se pudo validar la credencial con Google. Revisa la conectividad del servidor.");
        }

        if (info == null)
        {
            _logger.LogWarning("Google rechazó la credencial recibida (tokeninfo).");
            return (null, "La credencial de Google no es válida o expiró.");
        }

        if (!string.Equals(info.Aud, _googleClientId, StringComparison.Ordinal))
        {
            _logger.LogWarning("Google aud={Aud} no coincide con ClientId configurado={ClientId}.", info.Aud, _googleClientId);
            return (null, "La credencial de Google no corresponde a esta aplicación.");
        }

        if (!string.Equals(info.EmailVerified, "true", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Correo de Google no verificado para sub={Sub}.", info.Sub);
            return (null, "El correo de Google no está verificado.");
        }

        string email = (info.Email ?? string.Empty).Trim().ToLowerInvariant();
        string subject = (info.Sub ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(subject))
        {
            return (null, "La cuenta de Google no contiene la información requerida.");
        }

        UserAccountEntity? account = await _db.UserAccounts
            .FirstOrDefaultAsync(u => u.GoogleSubject == subject || (u.Email != null && u.Email.ToLower() == email));

        if (account == null)
        {
            string displayName = string.IsNullOrWhiteSpace(info.Name)
                ? email[..email.IndexOf('@')]
                : info.Name.Trim();

            account = new UserAccountEntity
            {
                Username = email,
                PasswordHash = string.Empty,
                Role = "Tutor",
                DisplayName = displayName,
                Email = email,
                GoogleSubject = subject,
                CreatedAtUtc = DateTime.UtcNow
            };

            _db.UserAccounts.Add(account);
            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "No se pudo crear la cuenta de Google para {Email}.", email);
                return (null, "No se pudo guardar la cuenta de Google en la base de datos. Revisa los logs del servidor.");
            }
            _logger.LogInformation("Cuenta creada vía Google: {Username} ({Email})", account.Username, email);
        }
        else
        {
            bool changed = false;
            if (string.IsNullOrWhiteSpace(account.GoogleSubject))
            {
                account.GoogleSubject = subject;
                changed = true;
            }
            if (string.IsNullOrWhiteSpace(account.Email))
            {
                account.Email = email;
                changed = true;
            }
            if (string.IsNullOrWhiteSpace(account.DisplayName) && !string.IsNullOrWhiteSpace(info.Name))
            {
                account.DisplayName = info.Name.Trim();
                changed = true;
            }
            if (changed)
            {
                try
                {
                    await _db.SaveChangesAsync();
                }
                catch (DbUpdateException ex)
                {
                    _logger.LogError(ex, "No se pudo vincular la cuenta de Google {Email}.", email);
                    return (null, "No se pudo vincular la cuenta de Google en la base de datos.");
                }
            }
        }

        return (IssueToken(account), null);
    }

    public (bool IsValid, int UserId, string Username, string Role, string DisplayName) ValidateJwtToken(string? bearerToken)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return (false, 0, string.Empty, string.Empty, string.Empty);
        }

        string token = bearerToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? bearerToken["Bearer ".Length..].Trim()
            : bearerToken.Trim();

        string[] parts = token.Split('.');
        if (parts.Length != 3)
        {
            return (false, 0, string.Empty, string.Empty, string.Empty);
        }

        string unsignedToken = $"{parts[0]}.{parts[1]}";
        string expectedSig = ComputeHmacSha256Base64Url(unsignedToken);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(parts[2]),
                Encoding.ASCII.GetBytes(expectedSig)))
        {
            return (false, 0, string.Empty, string.Empty, string.Empty);
        }

        try
        {
            byte[] payloadBytes = Base64UrlDecode(parts[1]);
            using JsonDocument doc = JsonDocument.Parse(payloadBytes);
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("exp", out JsonElement expProp))
            {
                long expUnix = expProp.GetInt64();
                if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expUnix)
                {
                    return (false, 0, string.Empty, string.Empty, string.Empty);
                }
            }

            int uid = 0;
            if (root.TryGetProperty("uid", out var u))
            {
                if (u.ValueKind == JsonValueKind.Number) uid = u.GetInt32();
                else if (u.ValueKind == JsonValueKind.String) int.TryParse(u.GetString(), out uid);
            }

            string sub = root.TryGetProperty("sub", out var s) ? s.GetString() ?? "" : "";
            string role = root.TryGetProperty("role", out var r) ? r.GetString() ?? "" : "";
            string name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";

            return (true, uid, sub, role, name);
        }
        catch
        {
            return (false, 0, string.Empty, string.Empty, string.Empty);
        }
    }

    public static string HashPassword(string plainPassword)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{PasswordSalt}:{plainPassword}"));
        return Convert.ToHexString(bytes);
    }

    private AuthResponseDto IssueToken(UserAccountEntity account)
    {
        DateTime expiresUtc = DateTime.UtcNow.AddHours(12);
        string token = GenerateJwtToken(account, expiresUtc);
        return new AuthResponseDto(
            Token: token,
            Username: account.Username,
            Role: account.Role,
            DisplayName: account.DisplayName,
            ExpiresAtUtc: expiresUtc,
            FamilyId: account.FamilyId,
            FamilyRole: account.FamilyRole,
            FamilyName: account.Family?.Name);
    }

    private string GenerateJwtToken(UserAccountEntity account, DateTime expiresUtc)
    {
        string headerJson = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
        string payloadJson = JsonSerializer.Serialize(new
        {
            uid = account.Id,
            sub = account.Username,
            role = account.Role,
            name = account.DisplayName,
            iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            exp = new DateTimeOffset(expiresUtc).ToUnixTimeSeconds()
        });

        string headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        string payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        string unsignedToken = $"{headerB64}.{payloadB64}";
        string signatureB64 = ComputeHmacSha256Base64Url(unsignedToken);

        return $"{unsignedToken}.{signatureB64}";
    }

    private string ComputeHmacSha256Base64Url(string input)
    {
        using var hmac = new HMACSHA256(_jwtSecretBytes);
        byte[] sig = hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
        return Base64UrlEncode(sig);
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        string padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }

    private static bool IsValidEmail(string email)
    {
        if (email.Length > 200) return false;
        int at = email.IndexOf('@');
        if (at < 1 || at != email.LastIndexOf('@') || at == email.Length - 1) return false;
        if (email.Contains(' ') || email.Contains("..", StringComparison.Ordinal)) return false;
        string domain = email[(at + 1)..];
        return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
    }

    private static bool IsDuplicateKey(DbUpdateException ex)
    {
        string text = $"{ex.Message} {ex.InnerException?.Message}";
        return text.Contains("23505", StringComparison.OrdinalIgnoreCase)
            || text.Contains("duplicate key", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<GoogleTokenInfo?> VerifyGoogleCredentialAsync(string credential)
    {
        string url = "https://oauth2.googleapis.com/tokeninfo?id_token=" + Uri.EscapeDataString(credential);
        using HttpResponseMessage response = await GoogleHttpClient.GetAsync(url);
        string json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Google tokeninfo devolvió HTTP {Status}: {Body}", (int)response.StatusCode, json);
            return null;
        }

        return JsonSerializer.Deserialize<GoogleTokenInfo>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    private sealed class GoogleTokenInfo
    {
        public string? Aud { get; set; }
        public string? Sub { get; set; }
        public string? Email { get; set; }
        public JsonElement? Email_Verified { get; set; }
        public string? Name { get; set; }

        // Google tokeninfo devuelve "true" como string, pero toleramos booleano.
        public string? EmailVerified => Email_Verified?.ValueKind switch
        {
            JsonValueKind.String => Email_Verified.Value.GetString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }
}
