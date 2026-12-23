using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AO.Watcher;

/// <summary>
/// Servicio Guardián en Session 0 (RNF-03: Resiliencia y Anti-Tampering).
/// Supervisa continuamente el proceso AO.Agent.exe y lo reinicia en la sesión interactiva del usuario
/// en menos de 3 segundos ante cualquier terminación forzada.
/// </summary>
public class WatchdogWorker : BackgroundService
{
    private readonly ILogger<WatchdogWorker> _logger;
    private readonly string _agentProcessName;
    private readonly string _configuredAgentPath;
    private readonly int _checkIntervalMs;

    public WatchdogWorker(ILogger<WatchdogWorker> logger, IConfiguration? configuration = null)
    {
        _logger = logger;
        _agentProcessName = configuration?.GetValue<string>("WatchdogSettings:AgentProcessName") ?? "AO.Agent";
        _configuredAgentPath = configuration?.GetValue<string>("WatchdogSettings:AgentExecutablePath")
                               ?? @"C:\Program Files\AutorreguladorOcio\AO.Agent.exe";

        // RNF-03: El reinicio debe completarse en < 3 segundos (intervalo por defecto 1500 ms)
        int rawInterval = configuration?.GetValue<int>("WatchdogSettings:CheckIntervalMs") ?? 1500;
        _checkIntervalMs = Math.Clamp(rawInterval, 500, 2500);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Servicio Watchdog iniciado en Sesión 0. Supervisando '{Agent}' cada {Interval} ms (RNF-03 < 3s).",
            _agentProcessName,
            _checkIntervalMs);

        while (!stoppingToken.IsCancellationRequested)
        {
            bool isRunning = IsAgentProcessRunning();

            if (!isRunning)
            {
                _logger.LogWarning("¡ALERTA RNF-03! Agente '{Agent}' caído. Ejecutando puente Inter-Sesión...", _agentProcessName);
                LevantarAgenteEnSesionUsuario();
            }

            await Task.Delay(_checkIntervalMs, stoppingToken);
        }
    }

    private bool IsAgentProcessRunning()
    {
        Process[] processes = Process.GetProcessesByName(_agentProcessName);
        bool running = processes.Length > 0;

        // Liberar handles nativos de kernel para evitar fugas de memoria en ejecución 24/7
        foreach (Process proc in processes)
        {
            proc.Dispose();
        }

        return running;
    }

    private string? ResolveAgentExecutablePath()
    {
        if (File.Exists(_configuredAgentPath))
        {
            return _configuredAgentPath;
        }

        string localCandidate = Path.Combine(AppContext.BaseDirectory, "AO.Agent.exe");
        if (File.Exists(localCandidate))
        {
            return localCandidate;
        }

        return null;
    }

    private void LevantarAgenteEnSesionUsuario()
    {
        string? agentPath = ResolveAgentExecutablePath();
        if (string.IsNullOrEmpty(agentPath))
        {
            _logger.LogError(
                "No se encontró el ejecutable del agente en '{ConfiguredPath}' ni en '{BaseDir}'.",
                _configuredAgentPath,
                AppContext.BaseDirectory);
            return;
        }

        IntPtr userToken = IntPtr.Zero;
        IntPtr envBlock = IntPtr.Zero;
        PROCESS_INFORMATION pi = default;

        try
        {
            // 1. Obtener el ID de la sesión del usuario activo en consola (Sesión 1+)
            uint activeSessionId = WTSGetActiveConsoleSessionId();
            if (activeSessionId == 0xFFFFFFFF)
            {
                _logger.LogWarning("No hay ningún usuario logueado en la sesión interactiva.");
                return;
            }

            // 2. Obtener el token de seguridad del usuario activo
            if (!WTSQueryUserToken(activeSessionId, out userToken))
            {
                int err = Marshal.GetLastWin32Error();
                _logger.LogError("Fallo al obtener el token del usuario activo (Sesión {Session}). Error Win32: {Error}", activeSessionId, err);
                return;
            }

            // 3. Crear el bloque de variables de entorno del usuario (LocalAppData, UserProfile, etc.)
            CreateEnvironmentBlock(out envBlock, userToken, false);
            uint dwCreationFlags = envBlock != IntPtr.Zero ? 0x00000400U : 0U; // CREATE_UNICODE_ENVIRONMENT

            // 4. Configurar el escritorio interactivo del usuario
            var si = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = @"winsta0\default"
            };

            string workingDirectory = Path.GetDirectoryName(agentPath)!;
            string commandLine = $"\"{agentPath}\"";

            // 5. Lanzar el proceso en la sesión del usuario desde Session 0
            bool result = CreateProcessAsUser(
                userToken,
                null,
                commandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                false,
                dwCreationFlags,
                envBlock,
                workingDirectory,
                ref si,
                out pi);

            if (result)
            {
                _logger.LogInformation("Agente '{Agent}' reiniciado exitosamente en Sesión {Session} (PID: {Pid}).", _agentProcessName, activeSessionId, pi.dwProcessId);
            }
            else
            {
                int err = Marshal.GetLastWin32Error();
                _logger.LogError("Fallo en CreateProcessAsUser. Error Win32: {Error}", err);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Excepción crítica en el puente Inter-Sesión.");
        }
        finally
        {
            // Limpieza estricta de handles no administrados
            if (envBlock != IntPtr.Zero) DestroyEnvironmentBlock(envBlock);
            if (userToken != IntPtr.Zero) CloseHandle(userToken);
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
        }
    }

    #region P/Invoke Win32 API (Cruce de Sesiones Session 0 -> Session 1+)

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr Token);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr lpEnvironment, IntPtr hToken, bool bInherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(
        IntPtr hToken,
        string? lpApplicationName,
        string? lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hSnapshot);

    #endregion
}
