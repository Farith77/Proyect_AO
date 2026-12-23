using System;
using System.Runtime.InteropServices;

namespace AO.Agent.Capture;

/// <summary>
/// Detector de inactividad física de teclado y ratón mediante API nativa Win32 (RF-02).
/// </summary>
public class IdleTracker
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    /// <summary>
    /// Devuelve el tiempo en segundos que el usuario ha estado sin tocar el ratón o teclado.
    /// </summary>
    public static double ObtenerTiempoInactivoSegundos()
    {
        var lii = new LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>(),
            dwTime = 0
        };

        if (GetLastInputInfo(ref lii))
        {
            // Aritmética sin signo (unchecked) para evitar errores tras 49.7 días de uptime
            uint sistemaTicks = unchecked((uint)Environment.TickCount64);
            uint diferenciaTicks = unchecked(sistemaTicks - lii.dwTime);
            return diferenciaTicks / 1000.0;
        }

        return 0.0;
    }
}
