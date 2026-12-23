using System;
using System.Runtime.InteropServices;

namespace AO.Agent.Enforcement;

/// <summary>
/// Ejecutor de cierre selectivo de pestaña en navegadores web (RF-09, IL-05, RNF-01).
/// Cierra únicamente la pestaña infractora enviando el atajo nativo Ctrl+W cuando la ventana sigue en foco,
/// preservando las demás pestañas productivas abiertas.
/// </summary>
public sealed class BrowserTabBlocker
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private const byte VK_CONTROL = 0x11;
    private const byte VK_W = 0x57;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private IntPtr _lastClosedHwnd = IntPtr.Zero;
    private string _lastClosedTitle = string.Empty;
    private DateTime _lastCloseTimestampUtc = DateTime.MinValue;

    /// <summary>
    /// Cierra selectivamente la pestaña activa del navegador en primer plano.
    /// Incluye salvaguarda de foco y ventana de enfriamiento para no cerrar pestañas de estudio contiguas.
    /// </summary>
    public bool CloseActiveOffendingTab(IntPtr browserHwnd, string offendingTitle)
    {
        if (browserHwnd == IntPtr.Zero) return false;

        // Salvaguarda 1: Verificar que el navegador infractor continúe siendo la ventana en primer plano
        if (GetForegroundWindow() != browserHwnd)
        {
            return false;
        }

        DateTime now = DateTime.UtcNow;

        // Salvaguarda 2: Si acabamos de enviar Ctrl+W a esta misma pestaña hace menos de 800 ms,
        // esperamos a que el navegador actualice el título de la siguiente pestaña.
        if (browserHwnd == _lastClosedHwnd &&
            string.Equals(offendingTitle, _lastClosedTitle, StringComparison.Ordinal) &&
            (now - _lastCloseTimestampUtc).TotalMilliseconds < 800)
        {
            return false;
        }

        try
        {
            // Enviar secuencia atómica Ctrl + W a la ventana del navegador en foco
            keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
            keybd_event(VK_W, 0, 0, UIntPtr.Zero);
            keybd_event(VK_W, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);

            _lastClosedHwnd = browserHwnd;
            _lastClosedTitle = offendingTitle ?? string.Empty;
            _lastCloseTimestampUtc = now;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
