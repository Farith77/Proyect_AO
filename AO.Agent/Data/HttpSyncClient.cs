using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AO.Core.Models;

namespace AO.Agent.Data;

/// <summary>
/// Cliente de sincronización bidireccional tolerante a fallos (RF-10):
/// 1. Envía lotes idempotentes de telemetría, transacciones de billetera (Guid), estado de saldo y recursos de Zona Gris.
/// 2. Descarga actualizaciones de políticas, diccionario léxico Naive Bayes y parámetros económicos (R, P, D_max).
/// </summary>
public class HttpSyncClient
{
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Evento disparado cuando el servidor entrega una nueva versión del catálogo de políticas o diccionario léxico.
    /// </summary>
    public static event Action? OnPoliciesOrVocabularyUpdated;

    /// <summary>
    /// Evento disparado cuando el servidor actualiza los parámetros económicos de la billetera (R, P, D_max).
    /// </summary>
    public static event Action<RemoteWalletParametersDto>? OnWalletParametersUpdated;

    /// <summary>
    /// Ejecuta el ciclo completo de sincronización (Subida por lotes idempotentes + Descarga de políticas).
    /// </summary>
    public static async Task SincronizarDatosAsync(string baseOrTelemetryUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseOrTelemetryUrl)) return;

        string baseUrl = ExtractBaseApiUrl(baseOrTelemetryUrl);
        string mac = ObtenerMacAddress();

        await SubirLoteIdempotenteAsync(baseUrl, mac, ct);
        await DescargarPoliticasYVocabularioAsync(baseUrl, mac, ct);
    }

    private static async Task SubirLoteIdempotenteAsync(string baseUrl, string macAddress, CancellationToken ct)
    {
        try
        {
            var registrosPendientes = LocalDbContext.ObtenerTelemetriaNoSincronizada();
            var transaccionesPendientes = LocalDbContext.ObtenerTransaccionesNoSincronizadas();
            var zonaGrisPendiente = LocalDbContext.ObtenerRecursosZonaGrisNoSincronizados();
            WalletState walletActual = LocalDbContext.CargarEstadoBilletera();

            if (registrosPendientes.Count == 0 && transaccionesPendientes.Count == 0 && zonaGrisPendiente.Count == 0)
            {
                return;
            }

            var payload = new SyncPayload
            {
                mac_address = macAddress,
                device_timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                wallet_balance_seconds = walletActual.BalanceSeconds,
                wallet_status = (int)walletActual.Status,
                telemetry_data = registrosPendientes,
                wallet_transactions = transaccionesPendientes.Select(t => new WalletTransactionSyncDto
                {
                    transaction_id = t.TransactionId,
                    timestamp_utc = t.TimestampUtc.ToString("O"),
                    type = (int)t.Type,
                    delta_seconds = t.DeltaSeconds,
                    balance_after_seconds = t.BalanceAfterSeconds,
                    process_name = t.ProcessName,
                    window_title = t.WindowTitle,
                    applied_color = (int)t.AppliedColor,
                    applied_level = (int)t.AppliedLevel
                }).ToList(),
                unknown_resources = zonaGrisPendiente
            };

            string jsonBody = JsonSerializer.Serialize(payload, JsonOptions);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/telemetria")
            {
                Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
            };

            string? deviceToken = LocalDbContext.ObtenerDeviceToken();
            if (!string.IsNullOrWhiteSpace(deviceToken))
            {
                request.Headers.Add("X-Device-Token", deviceToken);
            }

            using HttpResponseMessage response = await Client.SendAsync(request, ct);

            if (response.IsSuccessStatusCode)
            {
                Console.ForegroundColor = ConsoleColor.Blue;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [SYNC OK] Lote sincronizado ({registrosPendientes.Count} logs, {transaccionesPendientes.Count} tx, {zonaGrisPendiente.Count} zona gris) -> {baseUrl}");
                Console.ResetColor();

                if (registrosPendientes.Count > 0)
                {
                    LocalDbContext.MarcarComoSincronizados(registrosPendientes.Select(r => r.Id).ToList());
                }
                if (transaccionesPendientes.Count > 0)
                {
                    LocalDbContext.MarcarTransaccionesComoSincronizadas(transaccionesPendientes.Select(t => t.TransactionId));
                }
                if (zonaGrisPendiente.Count > 0)
                {
                    LocalDbContext.MarcarRecursosZonaGrisComoSincronizados(zonaGrisPendiente.Select(z => z.Id));
                }
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [SYNC WARN] Servidor respondió HTTP {(int)response.StatusCode} en {baseUrl}/api/telemetria");
                Console.ResetColor();
            }
        }
        catch (HttpRequestException)
        {
            // Modo Offline-First activo (RNF-04): los datos permanecen seguros en SQLite WAL
            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [MODO OFFLINE] Servidor {baseUrl} no disponible. Datos resguardados en SQLite WAL.");
            Console.ResetColor();
        }
        catch (TaskCanceledException)
        {
            // Timeout de red: se reintentará en el próximo ciclo
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [ERROR SYNC SUBIDA] {ex.Message}");
        }
    }

    public static async Task DescargarPoliticasYVocabularioAsync(string baseOrTelemetryUrl, string? macAddress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseOrTelemetryUrl)) return;

        string baseUrl = ExtractBaseApiUrl(baseOrTelemetryUrl);
        string mac = macAddress ?? ObtenerMacAddress();

        try
        {
            using HttpResponseMessage response = await Client.GetAsync($"{baseUrl}/api/policies/sync?macAddress={Uri.EscapeDataString(mac)}", ct);
            if (!response.IsSuccessStatusCode) return;

            string json = await response.Content.ReadAsStringAsync(ct);
            var syncPackage = JsonSerializer.Deserialize<PolicySyncPackageDto>(json, JsonOptions);
            if (syncPackage == null) return;

            if (syncPackage.rules != null || syncPackage.lexical_tokens != null)
            {
                LocalDbContext.ReemplazarCatalogoPoliticasYTokens(syncPackage.rules, syncPackage.lexical_tokens);
                OnPoliciesOrVocabularyUpdated?.Invoke();
            }

            if (syncPackage.wallet_parameters != null)
            {
                OnWalletParametersUpdated?.Invoke(syncPackage.wallet_parameters);
            }
        }
        catch (HttpRequestException)
        {
            // Operación 100% Offline-First con la última versión en SQLite (RNF-04)
        }
        catch (TaskCanceledException)
        {
            // Timeout silencioso
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [ERROR SYNC DESCARGA] {ex.Message}");
        }
    }

    /// <summary>
    /// Solicita un código temporal de vinculación (ej. "A7K9-M2") al servidor (Device Code Flow inverso).
    /// </summary>
    public static async Task<PairingCodeResponseDto?> SolicitarCodigoVinculacionAsync(
        string baseOrTelemetryUrl,
        string macAddress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseOrTelemetryUrl)) return null;
        string baseUrl = ExtractBaseApiUrl(baseOrTelemetryUrl);

        try
        {
            string body = JsonSerializer.Serialize(new
            {
                macAddress,
                hostname = Environment.MachineName
            });

            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using HttpResponseMessage response = await Client.PostAsync($"{baseUrl}/api/dispositivos/pair/request", content, ct);
            if (!response.IsSuccessStatusCode) return null;

            string json = await response.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<PairingCodeResponseDto>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Consulta el estado de aprobación de un código temporal de vinculación.
    /// </summary>
    public static async Task<PairingPollResponseDto?> ConsultarEstadoVinculacionAsync(
        string baseOrTelemetryUrl,
        string code,
        string macAddress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(baseOrTelemetryUrl) || string.IsNullOrWhiteSpace(code)) return null;
        string baseUrl = ExtractBaseApiUrl(baseOrTelemetryUrl);

        try
        {
            string url = $"{baseUrl}/api/dispositivos/pair/poll?code={Uri.EscapeDataString(code)}&macAddress={Uri.EscapeDataString(macAddress)}";
            using HttpResponseMessage response = await Client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return null;

            string json = await response.Content.ReadAsStringAsync(ct);
            return JsonSerializer.Deserialize<PairingPollResponseDto>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static string ExtractBaseApiUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        string trimmed = url.Trim().TrimEnd('/');
        int apiIndex = trimmed.IndexOf("/api/", StringComparison.OrdinalIgnoreCase);
        return apiIndex > 0 ? trimmed[..apiIndex] : trimmed;
    }

    /// <summary>
    /// Obtiene la dirección MAC física de la tarjeta de red activa excluyendo adaptadores virtuales.
    /// </summary>
    public static string ObtenerMacAddress()
    {
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                string descripcion = ni.Description.ToLowerInvariant();
                string nombre = ni.Name.ToLowerInvariant();

                if (descripcion.Contains("hyper-v") ||
                    descripcion.Contains("virtual") ||
                    descripcion.Contains("wsl") ||
                    descripcion.Contains("vmware") ||
                    descripcion.Contains("pseudo") ||
                    nombre.Contains("veth"))
                {
                    continue;
                }

                byte[] bytes = ni.GetPhysicalAddress().GetAddressBytes();
                if (bytes.Length == 6)
                {
                    return string.Join(":", bytes.Select(b => b.ToString("X2")));
                }
            }
        }
        catch
        {
            // Fallback seguro
        }

        return "00:00:00:00:00:00";
    }
}

public class SyncPayload
{
    public string mac_address { get; set; } = "";
    public string device_timestamp { get; set; } = "";
    public double wallet_balance_seconds { get; set; }
    public int wallet_status { get; set; }
    public List<TelemetryItemDto> telemetry_data { get; set; } = [];
    public List<WalletTransactionSyncDto> wallet_transactions { get; set; } = [];
    public List<UnknownResourceItemDto> unknown_resources { get; set; } = [];
}

public class WalletTransactionSyncDto
{
    public Guid transaction_id { get; set; }
    public string timestamp_utc { get; set; } = "";
    public int type { get; set; }
    public double delta_seconds { get; set; }
    public double balance_after_seconds { get; set; }
    public string process_name { get; set; } = "";
    public string window_title { get; set; } = "";
    public int applied_color { get; set; }
    public int applied_level { get; set; }
}

public class PolicySyncPackageDto
{
    public int version { get; set; }
    public List<PolicyRule>? rules { get; set; }
    public List<LexicalToken>? lexical_tokens { get; set; }
    public RemoteWalletParametersDto? wallet_parameters { get; set; }
}

public class RemoteWalletParametersDto
{
    public double conversion_rate_r { get; set; } = 0.5;
    public double penalty_factor_p { get; set; } = 2.0;
    public double max_overdraft_seconds { get; set; } = 600.0;
    public bool is_overdraft_enabled_by_tutor { get; set; } = true;
    public int default_daily_minutes { get; set; } = 20;
    public bool keep_accumulated_time_across_days { get; set; } = false;
}

public class PairingCodeResponseDto
{
    public string code { get; set; } = "";
    public string expires_at_utc { get; set; } = "";
    public int poll_interval_seconds { get; set; } = 3;
}

public class PairingPollResponseDto
{
    public string status { get; set; } = "pending";
    public string? device_token { get; set; }
    public string? student_profile { get; set; }
    public string? mac_address { get; set; }
}
