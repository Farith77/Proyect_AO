using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;

namespace AO.Server.Hubs;

/// <summary>
/// Hub de control en tiempo real SignalR (/hubs/control).
/// Permite sincronización instantánea de políticas (SyncPoliciesNow) y desbloqueo/recarga remota de emergencia (ForceUnlock - RF-13).
/// </summary>
public class ControlHub : Hub
{
    public const string AgentsGroup = "ao_agents_all";

    public static string GetWorkstationGroup(string macAddress)
        => $"workstation:{(macAddress ?? string.Empty).Trim().ToUpperInvariant()}";

    /// <summary>
    /// Invocado por AO.Agent (RealtimeSyncClient) inmediatamente después del handshake WebSocket/SignalR.
    /// </summary>
    public async Task RegisterWorkstation(string macAddress)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, AgentsGroup);

        if (!string.IsNullOrWhiteSpace(macAddress))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, GetWorkstationGroup(macAddress));
        }
    }

    /// <summary>
    /// Permite que un cliente Tutor conectado por SignalR solicite la sincronización inmediata de todos los agentes.
    /// </summary>
    public async Task BroadcastSyncPoliciesNow()
    {
        await Clients.Group(AgentsGroup).SendAsync("SyncPoliciesNow");
    }

    /// <summary>
    /// Permite que un cliente Tutor conectado por SignalR envíe un desbloqueo remoto a una estación específica.
    /// </summary>
    public async Task SendForceUnlock(string macAddress, double grantedSeconds, string reason)
    {
        await Clients.Group(GetWorkstationGroup(macAddress)).SendAsync("ForceUnlock", grantedSeconds, reason);
    }
}
