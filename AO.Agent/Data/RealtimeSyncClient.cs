using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AO.Agent.Data;

/// <summary>
/// Cliente en tiempo real compatible con el protocolo JSON de ASP.NET Core SignalR (/hubs/control)
/// sobre WebSockets nativos (0 dependencias pesadas para cumplir RNF-02 &lt; 65 MB RAM).
/// Escucha los comandos del Tutor: ForceUnlock y SyncPoliciesNow.
/// </summary>
public sealed class RealtimeSyncClient
{
    private const char RecordSeparator = '\u001e';

    /// <summary>
    /// Evento disparado cuando el Tutor envía un desbloqueo o recarga remota de emergencia (ForceUnlock - RF-13).
    /// Parámetros: (double grantedSeconds, string reason).
    /// </summary>
    public event Action<double, string>? OnForceUnlockReceived;

    /// <summary>
    /// Evento disparado cuando el Tutor modifica políticas o cataloga un recurso de la Zona Gris (SyncPoliciesNow - RF-11, RF-12).
    /// </summary>
    public event Func<Task>? OnSyncPoliciesNowReceived;

    public async Task RunPersistentConnectionAsync(string baseOrTelemetryUrl, CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(baseOrTelemetryUrl)) return;

        string wsHubUrl = BuildSignalRWebSocketUrl(baseOrTelemetryUrl);
        string macAddress = HttpSyncClient.ObtenerMacAddress();

        while (!stoppingToken.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            try
            {
                await ws.ConnectAsync(new Uri(wsHubUrl), stoppingToken);

                // 1. Handshake SignalR JSON Protocol v1
                await SendSignalRFrameAsync(ws, "{\"protocol\":\"json\",\"version\":1}", stoppingToken);

                // 2. Registrar estación de trabajo en el grupo por MAC Address
                string registerPayload = JsonSerializer.Serialize(new
                {
                    type = 1,
                    target = "RegisterWorkstation",
                    arguments = new object[] { macAddress }
                });
                await SendSignalRFrameAsync(ws, registerPayload, stoppingToken);

                // 3. Bucle de escucha de mensajes entrantes del ControlHub
                await ReceiveLoopAsync(ws, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Si el servidor está desconectado (Modo Offline RNF-04), esperar 15s antes de reintentar sin consumir CPU
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        var messageBuffer = new StringBuilder();

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            WebSocketReceiveResult result = await ws.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                break;
            }

            messageBuffer.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (!result.EndOfMessage) continue;

            string rawPayload = messageBuffer.ToString();
            messageBuffer.Clear();

            string[] frames = rawPayload.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries);
            foreach (string frame in frames)
            {
                await ProcessSignalRFrameAsync(ws, frame, ct);
            }
        }
    }

    private async Task ProcessSignalRFrameAsync(ClientWebSocket ws, string jsonFrame, CancellationToken ct)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonFrame);
            JsonElement root = doc.RootElement;

            if (!root.TryGetProperty("type", out JsonElement typeProp)) return;
            int msgType = typeProp.GetInt32();

            // Tipo 6 en SignalR = Ping -> Responder con Pong {"type":6}
            if (msgType == 6)
            {
                await SendSignalRFrameAsync(ws, "{\"type\":6}", ct);
                return;
            }

            // Tipo 1 en SignalR = Invocation (ForceUnlock / SyncPoliciesNow)
            if (msgType == 1 && root.TryGetProperty("target", out JsonElement targetProp))
            {
                string target = targetProp.GetString() ?? string.Empty;

                if (string.Equals(target, "ForceUnlock", StringComparison.OrdinalIgnoreCase))
                {
                    double grantedSeconds = 900.0; // Por defecto 15 min si no se especifica
                    string reason = "Desbloqueo remoto de emergencia del Tutor";

                    if (root.TryGetProperty("arguments", out JsonElement args) && args.ValueKind == JsonValueKind.Array)
                    {
                        int len = args.GetArrayLength();
                        if (len >= 1 && args[0].TryGetDouble(out double secs))
                        {
                            grantedSeconds = secs;
                        }
                        if (len >= 2 && args[1].ValueKind == JsonValueKind.String)
                        {
                            reason = args[1].GetString() ?? reason;
                        }
                    }

                    OnForceUnlockReceived?.Invoke(grantedSeconds, reason);
                }
                else if (string.Equals(target, "SyncPoliciesNow", StringComparison.OrdinalIgnoreCase))
                {
                    if (OnSyncPoliciesNowReceived != null)
                    {
                        await OnSyncPoliciesNowReceived.Invoke();
                    }
                }
            }
        }
        catch
        {
            // Ignorar tramas malformadas
        }
    }

    private static Task SendSignalRFrameAsync(ClientWebSocket ws, string jsonPayload, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(jsonPayload + RecordSeparator);
        return ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
    }

    private static string BuildSignalRWebSocketUrl(string baseOrTelemetryUrl)
    {
        string baseUrl = HttpSyncClient.ExtractBaseApiUrl(baseOrTelemetryUrl);
        if (baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = "wss://" + baseUrl["https://".Length..];
        }
        else if (baseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = "ws://" + baseUrl["http://".Length..];
        }
        return $"{baseUrl}/hubs/control";
    }
}
