using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AO.Agent.Capture;
using AO.Core.Models;
using AO.Core.Policies;
using AO.Core.Wallet;
using Xunit;
using Xunit.Abstractions;

namespace AO.Test.TechnicalTests;

/// <summary>
/// Prueba Técnica 1 (RNF-02: Eficiencia de Recursos en Estación de Trabajo):
/// Evalúa que el ciclo completo de 1 segundo del agente de escritorio (Captura Win32 + Extractor URL
/// + Motor de Políticas de 5 niveles + Diccionario Léxico Naive Bayes + Billetera de Tiempo)
/// mantenga un consumo promedio de CPU menor al 2.0% y una huella de memoria RAM administrada menor a 65 MB.
/// </summary>
public class PT01_AgentOverheadTests
{
    private readonly ITestOutputHelper _output;

    public PT01_AgentOverheadTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static PolicyEvaluator CreateBenchmarkEvaluator()
    {
        var rules = new List<PolicyRule>
        {
            new() { Id = 1, Color = ListColor.Red, Scope = MatchScope.Domain, Pattern = "bet365.com" },
            new() { Id = 2, Color = ListColor.White, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*github.com*", Priority = 50 },
            new() { Id = 3, Color = ListColor.Black, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*twitch.tv*", Priority = 50 },
            new() { Id = 4, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "code.exe" },
            new() { Id = 5, Color = ListColor.Yellow, Scope = MatchScope.Process, ProcessName = "explorer.exe" },
            new() { Id = 6, Color = ListColor.Black, Scope = MatchScope.Process, ProcessName = "steam.exe" }
        };

        var tokens = Enumerable.Range(1, 500).Select(i => new LexicalToken
        {
            Id = i,
            Token = $"termino_academico_{i}",
            WordCount = 1,
            WhiteCount = 12,
            BlackCount = 2
        }).ToList();

        var classifier = new NaiveBayesLexicalClassifier(tokens, thresholdTheta: 10.0);
        return new PolicyEvaluator(rules, classifier);
    }

    [Fact(DisplayName = "PT-01.1 (RNF-02): Ciclo de regulación de 1s (Captura Win32 + Core 5 niveles + Wallet) mantiene CPU < 2.0%")]
    public void CicloRegulacionWin32YCore_MantieneSobrecargaCpuInferiorAlDosPorCiento()
    {
        const int iteraciones = 30;
        const double periodoMuestreoMs = 1000.0; // Ciclo de 1 segundo (RF-01)
        var procesoActual = Process.GetCurrentProcess();
        var muestrasCpuEquivalentPercent = new List<double>(iteraciones);

        var urlExtractor = new BrowserUrlExtractor();
        var evaluator = CreateBenchmarkEvaluator();
        var walletEngine = new TimeWalletEngine();
        var walletState = new WalletState { BalanceSeconds = 600.0, ConversionRateR = 0.5 };

        // Calentamiento inicial de JIT y P/Invoke
        _ = ActiveWindowTracker.GetActiveWindowSnapshot();
        _ = IdleTracker.ObtenerTiempoInactivoSegundos();

        for (int i = 0; i < iteraciones; i++)
        {
            TimeSpan cpuInicio = procesoActual.TotalProcessorTime;

            ActiveWindowSnapshot snap = ActiveWindowTracker.GetActiveWindowSnapshot();
            double segundosInactivo = IdleTracker.ObtenerTiempoInactivoSegundos();
            string? domain = urlExtractor.ExtractIfBrowser(snap.Hwnd, snap.ProcessName, snap.WindowTitle);

            PolicyEvaluationResult eval = evaluator.Evaluate(new WindowEvaluationContext(snap.ProcessName, snap.WindowTitle, domain));
            WalletTickResult tick = walletEngine.ProcessTick(walletState, eval.Color, eval.Level, 1.0, segundosInactivo, snap.ProcessName, snap.WindowTitle);

            TimeSpan cpuFin = procesoActual.TotalProcessorTime;
            double cpuConsumidoMs = (cpuFin - cpuInicio).TotalMilliseconds;

            double porcentajeSobreCiclo1s = (cpuConsumidoMs / (periodoMuestreoMs * Environment.ProcessorCount)) * 100.0;
            muestrasCpuEquivalentPercent.Add(porcentajeSobreCiclo1s);

            Assert.True(segundosInactivo >= 0.0);
            Assert.NotNull(tick);
        }

        double promedioCpu = muestrasCpuEquivalentPercent.Average();
        double maximoCpu = muestrasCpuEquivalentPercent.Max();

        _output.WriteLine($"[PT-01.1 / RNF-02] Sobrecarga CPU promedio por ciclo (Ts=1s): {promedioCpu:F4}% | Pico máx: {maximoCpu:F4}%");

        // RNF-02 exige un consumo promedio de CPU estrictamente menor al 2.0%
        Assert.True(promedioCpu < 2.0, $"La sobrecarga media de CPU ({promedioCpu:F3}%) superó el umbral RNF-02 de 2.0%.");
    }

    [Fact(DisplayName = "PT-01.2 (RNF-02): Huella de memoria RAM administrada del motor y diccionarios se mantiene < 65 MB sin fugas")]
    public void CicloRegulacionWin32YCore_MantieneHuellaMemoriaInferiorA65MB()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long memoriaInicialBytes = GC.GetTotalMemory(forceFullCollection: true);

        var evaluator = CreateBenchmarkEvaluator();
        var walletEngine = new TimeWalletEngine();
        var walletState = new WalletState { BalanceSeconds = 300.0 };

        for (int i = 0; i < 100; i++)
        {
            var snap = ActiveWindowTracker.GetActiveWindowSnapshot();
            double idle = IdleTracker.ObtenerTiempoInactivoSegundos();
            var res = evaluator.Evaluate(new WindowEvaluationContext(snap.ProcessName, snap.WindowTitle));
            _ = walletEngine.ProcessTick(walletState, res.Color, res.Level, 1.0, idle, snap.ProcessName, snap.WindowTitle);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long memoriaFinalBytes = GC.GetTotalMemory(forceFullCollection: true);

        double managedHeapMb = memoriaFinalBytes / (1024.0 * 1024.0);
        double deltaMb = (memoriaFinalBytes - memoriaInicialBytes) / (1024.0 * 1024.0);

        _output.WriteLine($"[PT-01.2 / RNF-02] Memoria administrada total: {managedHeapMb:F2} MB | Variación neta tras 100 ciclos: {deltaMb:F2} MB");

        // RNF-02: Huella de memoria menor a 65 MB y sin fugas (< 5 MB de variación)
        Assert.True(managedHeapMb < 65.0, $"La huella de memoria ({managedHeapMb:F2} MB) superó el límite RNF-02 de 65 MB.");
        Assert.True(deltaMb < 5.0, $"Se detectó retención anómala de memoria (+{deltaMb:F2} MB).");
    }
}
