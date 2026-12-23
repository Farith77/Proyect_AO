using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AO.Agent.Capture;

/// <summary>
/// Instantánea enriquecida de la ventana en primer plano (RF-01: HWND, PID, ejecutable, ruta completa y título).
/// </summary>
public readonly record struct ActiveWindowSnapshot(
    IntPtr Hwnd,
    int Pid,
    string ProcessName,
    string ExecutablePath,
    string WindowTitle,
    Process? ProcessInstance);

public class VentanaItem
{
    public int Pid { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string Titulo { get; set; } = string.Empty;
}

public class ActiveWindowTracker
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private static readonly HashSet<string> ProcesosDelSistema = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "lockapp",
        "systemsettings",
        "applicationframehost",
        "textinputhost",
        "searchapp",
        "startmenuexperiencehost",
        "shellexperiencehost",
        "windowsterminal",
        "conhost",
        "searchhost"
    };

    /// <summary>
    /// Captura la instantánea completa de la ventana actualmente en primer plano (RF-01).
    /// </summary>
    public static ActiveWindowSnapshot GetActiveWindowSnapshot()
    {
        IntPtr handle = GetForegroundWindow();
        if (handle == IntPtr.Zero)
        {
            return new ActiveWindowSnapshot(IntPtr.Zero, 0, "idle.exe", string.Empty, "Sin Ventana Activa", null);
        }

        int len = GetWindowTextLength(handle);
        int capacity = Math.Max(256, len + 2);
        var buff = new StringBuilder(capacity);
        string titulo = GetWindowText(handle, buff, capacity) > 0 ? buff.ToString().Trim() : "Desconocido";

        try
        {
            GetWindowThreadProcessId(handle, out uint pid);
            if (pid == 0)
            {
                return new ActiveWindowSnapshot(handle, 0, "idle.exe", string.Empty, titulo, null);
            }

            string exePath = TryGetExecutablePath((int)pid);
            Process proceso = Process.GetProcessById((int)pid);
            string nombreExe = !string.IsNullOrEmpty(exePath)
                ? Path.GetFileName(exePath)
                : proceso.ProcessName + ".exe";

            return new ActiveWindowSnapshot(handle, (int)pid, nombreExe, exePath, titulo, proceso);
        }
        catch (ArgumentException)
        {
            return new ActiveWindowSnapshot(handle, 0, "desconocido.exe", string.Empty, "Ventana Cerrándose", null);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return new ActiveWindowSnapshot(handle, 0, "system_protected.exe", string.Empty, titulo, null);
        }
        catch
        {
            return new ActiveWindowSnapshot(handle, 0, "desconocido.exe", string.Empty, titulo, null);
        }
    }

    /// <summary>
    /// Método compatible con pruebas técnicas previas (PT-01).
    /// </summary>
    public static (string Titulo, string ProcessName, Process? Proceso) GetActiveWindowProcess()
    {
        ActiveWindowSnapshot snap = GetActiveWindowSnapshot();
        return (snap.WindowTitle, snap.ProcessName, snap.ProcessInstance);
    }

    /// <summary>
    /// Obtiene la ruta completa del ejecutable mediante QueryFullProcessImageName (Win32 ligero sin requerir permisos elevados).
    /// </summary>
    private static string TryGetExecutablePath(int pid)
    {
        IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess == IntPtr.Zero) return string.Empty;

        try
        {
            int size = 1024;
            var sb = new StringBuilder(size);
            if (QueryFullProcessImageName(hProcess, 0, sb, ref size))
            {
                return sb.ToString();
            }
        }
        catch
        {
            // Ignorar si el proceso es protegido
        }
        finally
        {
            CloseHandle(hProcess);
        }

        return string.Empty;
    }

    /// <summary>
    /// Enumera todas las ventanas activas y visibles en el sistema operativo.
    /// </summary>
    public static List<VentanaItem> ObtenerVentanasAbiertas()
    {
        var ventanas = new List<VentanaItem>();

        EnumWindows((hWnd, lParam) =>
        {
            if (!IsWindowVisible(hWnd)) return true;

            int length = GetWindowTextLength(hWnd);
            if (length == 0) return true;

            var builder = new StringBuilder(length + 1);
            GetWindowText(hWnd, builder, builder.Capacity);
            string titulo = builder.ToString().Trim();

            if (string.IsNullOrWhiteSpace(titulo)) return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            string rawProcessName = "desconocido";

            try
            {
                using var proc = Process.GetProcessById((int)pid);
                rawProcessName = proc.ProcessName;
            }
            catch
            {
                // El proceso pudo cerrarse antes de resolver el nombre
            }

            if (ProcesosDelSistema.Contains(rawProcessName))
            {
                return true;
            }

            ventanas.Add(new VentanaItem
            {
                Pid = (int)pid,
                ProcessName = rawProcessName + ".exe",
                Titulo = titulo
            });

            return true;
        }, IntPtr.Zero);

        return ventanas;
    }
}
