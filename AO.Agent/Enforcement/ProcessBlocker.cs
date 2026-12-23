using System;
using System.Collections.Frozen;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AO.Agent.Enforcement;

/// <summary>
/// Ejecutor de bloqueo para aplicaciones de escritorio dedicadas (RF-08, RNF-01).
/// Intenta cierre ordenado de ventana principal (WM_CLOSE) y fuerza la terminación del proceso si persiste.
/// </summary>
public sealed class ProcessBlocker
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_CLOSE = 0x0010;

    // Lista blanca de seguridad del sistema operativo y del propio sistema AO que jamás deben ser terminados
    private static readonly FrozenSet<string> ProtectedSystemProcesses = new[]
    {
        "idle.exe",
        "desconocido.exe",
        "system_protected.exe",
        "explorer.exe",
        "dwm.exe",
        "csrss.exe",
        "winlogon.exe",
        "wininit.exe",
        "services.exe",
        "lsass.exe",
        "svchost.exe",
        "taskmgr.exe",
        "applicationframehost.exe",
        "shellexperiencehost.exe",
        "startmenuexperiencehost.exe",
        "searchhost.exe",
        "textinputhost.exe",
        "lockapp.exe",
        "ao.agent.exe",
        "ao.watcher.exe"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Cierra la ventana o proceso de una aplicación dedicada clasificada como BLACK (sin saldo) o RED (RF-08).
    /// </summary>
    public bool BlockApplication(IntPtr hwnd, int pid, string processName, bool immediateKill = false)
    {
        if (pid <= 0 || string.IsNullOrWhiteSpace(processName)) return false;

        if (ProtectedSystemProcesses.Contains(processName.Trim()))
        {
            return false;
        }

        try
        {
            // 1. Enviar mensaje de cierre ordenado WM_CLOSE a la ventana activa
            if (hwnd != IntPtr.Zero)
            {
                PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }

            using Process proc = Process.GetProcessById(pid);

            if (!immediateKill)
            {
                // Espera breve (< 400 ms) para permitir que la app guarde su estado antes de forzar cierre (cumple RNF-01 < 2s)
                if (proc.WaitForExit(350))
                {
                    return true;
                }
            }

            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }

            return true;
        }
        catch (ArgumentException)
        {
            // El proceso ya terminó tras WM_CLOSE
            return true;
        }
        catch
        {
            return false;
        }
    }
}
