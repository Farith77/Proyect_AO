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

    public AuthService(TelemetryDbContext db, IConfiguration configuration)
    {
        _db = db;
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
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return null;
        }

        string normalizedUser = request.Username.Trim().ToLowerInvariant();
        string hash = HashPassword(request.Password);

        UserAccountEntity? account = await _db.UserAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Username.ToLower() == normalizedUser && u.PasswordHash == hash);

        if (account == null)
        {
            return null;
        }

        return IssueToken(account);
    }

    public async Task<(AuthResponseDto? Response, string? Error)> RegisterAsync(RegisterRequestDto request)
    {
        string username = (request.Username ?? string.Empty).Trim();
        string password = request.Password ?? string.Empty;
        string displayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? username
            : request.DisplayName.Trim();

        if (username.Length < 3 || username.Length > 50)
        {
            return (null, "El usuario debe tener entre 3 y 50 caracteres.");
        }

        if (password.Length < 6)
        {
            return (null, "La contraseña debe tener al menos 6 caracteres.");
        }

        if (!IsValidUsername(username))
        {
            return (null, "El usuario solo puede contener letras, números, punto, guion y guion bajo.");
        }

        string normalizedUser = username.ToLowerInvariant();
        bool exists = await _db.UserAccounts.AnyAsync(u => u.Username.ToLower() == normalizedUser);
        if (exists)
        {
            return (null, "Ese nombre de usuario ya está registrado.");
        }

        var account = new UserAccountEntity
        {
            Username = username,
            PasswordHash = HashPassword(password),
            Role = "Estudiante",
            DisplayName = displayName,
            CreatedAtUtc = DateTime.UtcNow
        };

        _db.UserAccounts.Add(account);
        await _db.SaveChangesAsync();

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
            return (null, $"No se pudo validar la cuenta de Google: {ex.Message}");
        }

        if (info == null)
        {
            return (null, "La credencial de Google no es válida.");
        }

        if (!string.Equals(info.Aud, _googleClientId, StringComparison.Ordinal))
        {
            return (null, "La credencial de Google no corresponde a esta aplicación.");
        }

        if (!string.Equals(info.EmailVerified, "true", StringComparison.OrdinalIgnoreCase))
        {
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
            string baseUsername = BuildUsernameFromEmail(email);
            string uniqueUsername = await EnsureUniqueUsernameAsync(baseUsername);
            string displayName = string.IsNullOrWhiteSpace(info.Name) ? uniqueUsername : info.Name.Trim();

            account = new UserAccountEntity
            {
                Username = uniqueUsername,
                PasswordHash = string.Empty,
                Role = "Estudiante",
                DisplayName = displayName,
                Email = email,
                GoogleSubject = subject,
                CreatedAtUtc = DateTime.UtcNow
            };

            _db.UserAccounts.Add(account);
            await _db.SaveChangesAsync();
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
                await _db.SaveChangesAsync();
            }
        }

        return (IssueToken(account), null);
    }

    public (bool IsValid, string Username, string Role, string DisplayName) ValidateJwtToken(string? bearerToken)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return (false, string.Empty, string.Empty, string.Empty);
        }

        string token = bearerToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? bearerToken["Bearer ".Length..].Trim()
            : bearerToken.Trim();

        string[] parts = token.Split('.');
        if (parts.Length != 3)
        {
            return (false, string.Empty, string.Empty, string.Empty);
        }

        string unsignedToken = $"{parts[0]}.{parts[1]}";
        string expectedSig = ComputeHmacSha256Base64Url(unsignedToken);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(parts[2]),
                Encoding.ASCII.GetBytes(expectedSig)))
        {
            return (false, string.Empty, string.Empty, string.Empty);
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
                    return (false, string.Empty, string.Empty, string.Empty);
                }
            }

            string sub = root.TryGetProperty("sub", out var s) ? s.GetString() ?? "" : "";
            string role = root.TryGetProperty("role", out var r) ? r.GetString() ?? "" : "";
            string name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";

            return (true, sub, role, name);
        }
        catch
        {
            return (false, string.Empty, string.Empty, string.Empty);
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
            ExpiresAtUtc: expiresUtc);
    }

    private string GenerateJwtToken(UserAccountEntity account, DateTime expiresUtc)
    {
        string headerJson = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
        string payloadJson = JsonSerializer.Serialize(new
        {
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

    private static bool IsValidUsername(string username)
    {
        foreach (char c in username)
        {
            if (!(char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-'))
            {
                return false;
            }
        }
        return true;
    }

    private static string BuildUsernameFromEmail(string email)
    {
        int at = email.IndexOf('@');
        string local = at > 0 ? email[..at] : email;
        var sb = new StringBuilder(local.Length);
        foreach (char c in local)
        {
            if (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-')
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        string cleaned = sb.Length >= 3 ? sb.ToString() : $"user{Guid.NewGuid():N}"[..10];
        return cleaned.Length > 30 ? cleaned[..30] : cleaned;
    }

    private async Task<string> EnsureUniqueUsernameAsync(string baseUsername)
    {
        string candidate = baseUsername;
        int suffix = 1;
        while (await _db.UserAccounts.AnyAsync(u => u.Username.ToLower() == candidate.ToLower()))
        {
            candidate = $"{baseUsername}{suffix}";
            suffix++;
            if (suffix > 9999)
            {
                candidate = $"{baseUsername}{Guid.NewGuid():N}"[..20];
                break;
            }
        }
        return candidate;
    }

    private static async Task<GoogleTokenInfo?> VerifyGoogleCredentialAsync(string credential)
    {
        string url = "https://oauth2.googleapis.com/tokeninfo?id_token=" + Uri.EscapeDataString(credential);
        using HttpResponseMessage response = await GoogleHttpClient.GetAsync(url);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        string json = await response.Content.ReadAsStringAsync();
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
        public string? Email_Verified { get; set; }
        public string? Name { get; set; }

        // tokeninfo returns email_verified as string "true"/"false"
        public string? EmailVerified => Email_Verified;
    }
}
