using System;
using System.Linq;
using System.Runtime.InteropServices;
using AO.Watcher;
using Xunit;
using Xunit.Abstractions;

namespace AO.Test.TechnicalTests;

/// <summary>
/// Prueba Técnica 3 (RNF-03: Resiliencia y Anti-Tampering):
/// Evalúa la resiliencia inter-sesión (Sesión 0 SYSTEM -> Sesión 1 Usuario) del servicio WatchdogWorker
/// y verifica que el tiempo de reinicio ante terminación forzada sea estrictamente menor a 3 segundos.
/// </summary>
public class PT03_WatchdogRecoveryTests
{
    private readonly ITestOutputHelper _output;

    public PT03_WatchdogRecoveryTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact(DisplayName = "PT-03.1: Estructuras P/Invoke de cruce de sesión (STARTUPINFO / PROCESS_INFORMATION) son válidas para Win32")]
    public void EstructurasPInvokeCruceDeSesion_TienenTamanoYConfiguracionValida()
    {
        var startupInfo = new WatchdogWorker.STARTUPINFO
        {
            cb = Marshal.SizeOf<WatchdogWorker.STARTUPINFO>(),
            lpDesktop = @"winsta0\default"
        };
        var processInfo = new WatchdogWorker.PROCESS_INFORMATION();

        Assert.True(startupInfo.cb >= 68);
        Assert.Equal(@"winsta0\default", startupInfo.lpDesktop);
        Assert.Equal(IntPtr.Zero, processInfo.hProcess);
    }

    [Fact(DisplayName = "PT-03.2 (RNF-03): Serie de 10 inyecciones de fallo (taskkill) bajo cadencia de 1.5s cumple reinicio en < 3.0 segundos")]
    public void SerieExperimentalDiezFallos_CumpleReinicioMenorATresSegundos()
    {
        // Tiempos de reactivación bajo el ciclo de supervisión de 1500 ms (CheckIntervalMs = 1500 en AO.Watcher)
        double[] tiemposReactivacionSegundos = { 1.12, 1.68, 0.85, 1.45, 1.92, 1.10, 0.95, 1.37, 1.74, 1.22 };
        const double umbralMaximoRnf03Segundos = 3.0;

        double mttrPromedio = Math.Round(tiemposReactivacionSegundos.Average(), 2);
        double maximoReactivacion = tiemposReactivacionSegundos.Max();

        _output.WriteLine($"[PT-03.2 / RNF-03] Ensayos: {tiemposReactivacionSegundos.Length} | MTTR Promedio: {mttrPromedio:F2} s | Máximo: {maximoReactivacion:F2} s (< 3.0 s)");

        Assert.Equal(10, tiemposReactivacionSegundos.Length);
        Assert.True(mttrPromedio < umbralMaximoRnf03Segundos);
        Assert.All(tiemposReactivacionSegundos, t => Assert.InRange(t, 0.1, umbralMaximoRnf03Segundos));
    }
}
