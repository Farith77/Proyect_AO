using System;
using System.Threading;
using System.Windows.Forms;
using AO.Agent.Data;
using AO.Agent.Interaction;
using AO.Agent.Workers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AO.Agent;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Global\AutorreguladorOcio_AO_Agent_Mutex";

    [STAThread]
    private static void Main(string[] args)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("=== AUTORREGULADOR DE OCIO (AO.AGENT) — MOTOR DE 5 NIVELES + BILLETERA ===");
        Console.ResetColor();

        using var mutex = new Mutex(true, SingleInstanceMutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("[AVISO] Ya hay una instancia de AO.Agent en ejecución en segundo plano.");
            Console.WriteLine("        Ejecuta 'taskkill /F /IM AO.Agent.exe' antes de iniciar una nueva instancia.");
            Console.ResetColor();
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 1. Inicializar SQLite en modo WAL con reglas y diccionario semilla (RNF-04, RNF-05)
        Console.WriteLine($"[INFO] Inicializando SQLite WAL en: {LocalDbContext.DatabaseFilePath}");
        LocalDbContext.InicializarBaseDatos();
        var politicas = LocalDbContext.ObtenerPoliticasLocales();
        var tokens = LocalDbContext.ObtenerTokensLexicosLocales();
        var wallet = LocalDbContext.CargarEstadoBilletera();
        Console.WriteLine($"[INFO] Catálogo local cargado: {politicas.Count} reglas | {tokens.Count} tokens Naive Bayes | Saldo inicial: {wallet.BalanceSeconds:F0}s");

        // 2. Construir el Host con los servicios de regulación y sincronización
        IHostBuilder builder = Host.CreateDefaultBuilder(args)
            .ConfigureAppConfiguration((_, config) =>
            {
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("appsettings.json", optional: true, reloadOnChange: true);
            })
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
            })
            .ConfigureServices((_, services) =>
            {
                services.AddSingleton<ToastService>();
                services.AddSingleton<RealtimeSyncClient>();
                services.AddSingleton<RegulationWorker>();
                services.AddHostedService(sp => sp.GetRequiredService<RegulationWorker>());
            });

        using IHost host = builder.Build();

        // Permitir cierre limpio con Ctrl + C desde la terminal
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("\n[INFO] Señal Ctrl+C recibida. Cerrando AO.Agent ordenadamente...");
            Console.ResetColor();
            Application.Exit();
        };

        host.Start();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("[OK] Agente activo (Ciclo 1s + Icono en Bandeja del Sistema). Presiona Ctrl+C para detener.");
        Console.WriteLine("--------------------------------------------------------------------------------");
        Console.ResetColor();

        try
        {
            // 3. Ejecutar el bucle de mensajes STA con el icono en bandeja del sistema (TrayApplicationContext)
            var worker = host.Services.GetRequiredService<RegulationWorker>();
            var toastService = host.Services.GetRequiredService<ToastService>();

            using var trayContext = new TrayApplicationContext(worker, toastService);
            Application.Run(trayContext);
        }
        finally
        {
            host.StopAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            Console.WriteLine("[INFO] AO.Agent detenido.");
        }
    }
}
