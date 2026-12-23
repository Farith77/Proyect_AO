using System;
using System.Threading;
using System.Threading.Tasks;
using AO.Agent.Capture;
using AO.Agent.Data;
using AO.Agent.Enforcement;
using AO.Agent.Interaction;
using AO.Core.Models;
using AO.Core.Policies;
using AO.Core.Wallet;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AO.Agent.Workers;

/// <summary>
/// Servicio principal de regulación en segundo plano (Ciclo de 1 segundo: Capture -> Core -> Enforcement / Data).
/// Orquesta la evaluación de políticas en 5 niveles, la Billetera de Tiempo, el bloqueo granular y la sincronización.
/// </summary>
public sealed class RegulationWorker : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly ToastService _toastService;
    private readonly RealtimeSyncClient _realtimeClient;
    private readonly BrowserUrlExtractor _urlExtractor = new();
    private readonly ProcessBlocker _processBlocker = new();
    private readonly BrowserTabBlocker _browserTabBlocker = new();
    private readonly TimeWalletEngine _walletEngine = new();

    private readonly object _stateLock = new();
    private WalletState _walletState;
    private PolicyEvaluator _policyEvaluator;
    private DailyResetPolicy _dailyResetPolicy;

    private readonly string _centralApiUrl;
    private readonly int _syncIntervalSeconds;
    private readonly double _lexicalThresholdTheta;

    /// <summary>
    /// Evento emitido en cada tick (1s) para refrescar la bandeja del sistema (TrayApplicationContext).
    /// </summary>
    public event Action<WalletState, ListColor, string>? OnStateUpdated;

    /// <summary>
    /// Evento emitido cuando el agente obtiene un código temporal de vinculación (Device Code Flow inverso).
    /// </summary>
    public event Action<string>? OnPairingCodeReady;

    /// <summary>
    /// Evento emitido cuando el Tutor aprueba la vinculación y el agente recibe su DeviceToken.
    /// </summary>
    public event Action<string>? OnDevicePaired;

    public string? CurrentPairingCode { get; private set; }
    public bool IsPaired => !string.IsNullOrWhiteSpace(LocalDbContext.ObtenerDeviceToken());

    public RegulationWorker(
        IConfiguration configuration,
        ToastService toastService,
        RealtimeSyncClient realtimeClient)
    {
        _configuration = configuration;
        _toastService = toastService;
        _realtimeClient = realtimeClient;

        _centralApiUrl = _configuration.GetValue("AgentSettings:CentralApiUrl", "http://localhost:5259/api/telemetria") ?? "";
        _syncIntervalSeconds = Math.Max(15, _configuration.GetValue("AgentSettings:SyncIntervalSeconds", 60));
        _lexicalThresholdTheta = _configuration.GetValue("AgentSettings:LexicalThresholdTheta", 10.0);

        double afkSeconds = _configuration.GetValue("AgentSettings:InactivityThresholdSeconds", 60.0);
        var resetMode = _configuration.GetValue("AgentSettings:DailyResetMode", DailyResetMode.TotalExpiration);
        double rolloverSeconds = _configuration.GetValue("AgentSettings:MaxDailyRolloverSeconds", 1800.0);

        _dailyResetPolicy = new DailyResetPolicy(resetMode, rolloverSeconds);
        _walletState = LocalDbContext.CargarEstadoBilletera();
        _walletState.AfkThresholdSeconds = afkSeconds > 0 ? afkSeconds : 60.0;

        _policyEvaluator = BuildEvaluatorFromLocalDb(_lexicalThresholdTheta);

        // Suscripción a eventos de actualización de políticas y comandos en tiempo real (SignalR)
        HttpSyncClient.OnPoliciesOrVocabularyUpdated += ReloadPoliciesFromLocalDb;
        HttpSyncClient.OnWalletParametersUpdated += ApplyRemoteWalletParameters;
        _realtimeClient.OnForceUnlockReceived += ApplyRemoteForceUnlock;
        _realtimeClient.OnSyncPoliciesNowReceived += TriggerImmediateSyncAsync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Descargar políticas del servidor inmediatamente al iniciar (0s) y conectar SignalR en paralelo
        _ = Task.Run(() => HttpSyncClient.DescargarPoliticasYVocabularioAsync(_centralApiUrl, ct: stoppingToken), stoppingToken);
        _ = Task.Run(() => _realtimeClient.RunPersistentConnectionAsync(_centralApiUrl, stoppingToken), stoppingToken);

        // Si el equipo aún no está vinculado, iniciar el Device Code Flow inverso (código -> aprobación Tutor -> DeviceToken)
        if (!IsPaired)
        {
            _ = Task.Run(() => RunDevicePairingLoopAsync(stoppingToken), stoppingToken);
        }
        else
        {
            var (_, _, profile) = LocalDbContext.ObtenerEstadoVinculacion();
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"[OK] Equipo vinculado como: {profile ?? "Estudiante"}");
            Console.ResetColor();
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        DateTime lastTickUtc = DateTime.UtcNow;
        DateTime nextSyncUtc = DateTime.UtcNow.AddSeconds(10);
        int telemetrySampleCounter = 0;

        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            DateTime nowUtc = DateTime.UtcNow;
            double elapsedSeconds = Math.Clamp((nowUtc - lastTickUtc).TotalSeconds, 0.5, 5.0);
            lastTickUtc = nowUtc;

            ExecuteRegulationStep(elapsedSeconds, nowUtc, ref telemetrySampleCounter);

            if (IsPaired && nowUtc >= nextSyncUtc)
            {
                nextSyncUtc = nowUtc.AddSeconds(_syncIntervalSeconds);
                _ = Task.Run(() => HttpSyncClient.SincronizarDatosAsync(_centralApiUrl, stoppingToken), stoppingToken);
            }
        }
    }

    private async Task RunDevicePairingLoopAsync(CancellationToken stoppingToken)
    {
        string mac = HttpSyncClient.ObtenerMacAddress();

        while (!stoppingToken.IsCancellationRequested && !IsPaired)
        {
            var codeResp = await HttpSyncClient.SolicitarCodigoVinculacionAsync(_centralApiUrl, mac, stoppingToken);
            if (codeResp == null || string.IsNullOrWhiteSpace(codeResp.code))
            {
                Console.ForegroundColor = ConsoleColor.DarkYellow;
                Console.WriteLine("[VINCULACIÓN] No se pudo contactar al servidor para obtener el código. Reintentando en 10s...");
                Console.ResetColor();
                try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); } catch { break; }
                continue;
            }

            CurrentPairingCode = codeResp.code;
            LocalDbContext.GuardarCodigoPendiente(codeResp.code);

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("================================================================");
            Console.WriteLine($"  CÓDIGO DE VINCULACIÓN PARA EL TUTOR:   {codeResp.code}");
            Console.WriteLine("  Abre el panel web, pulsa 'Vincular PC' e ingresa este código.");
            Console.WriteLine("================================================================");
            Console.ResetColor();

            OnPairingCodeReady?.Invoke(codeResp.code);

            int pollDelayMs = Math.Clamp(codeResp.poll_interval_seconds, 2, 10) * 1000;
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await Task.Delay(pollDelayMs, stoppingToken); } catch { return; }

                var poll = await HttpSyncClient.ConsultarEstadoVinculacionAsync(_centralApiUrl, codeResp.code, mac, stoppingToken);
                if (poll == null) continue;

                if (string.Equals(poll.status, "approved", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(poll.device_token))
                {
                    string profile = string.IsNullOrWhiteSpace(poll.student_profile) ? "Estudiante" : poll.student_profile;
                    LocalDbContext.GuardarDeviceToken(poll.device_token, profile);
                    CurrentPairingCode = null;

                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine($"[VINCULACIÓN OK] Equipo vinculado al perfil '{profile}'. Iniciando sincronización...");
                    Console.ResetColor();

                    OnDevicePaired?.Invoke(profile);
                    _ = Task.Run(() => HttpSyncClient.SincronizarDatosAsync(_centralApiUrl, stoppingToken), stoppingToken);
                    return;
                }

                if (string.Equals(poll.status, "expired", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(poll.status, "not_found", StringComparison.OrdinalIgnoreCase))
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine("[VINCULACIÓN] El código expiró. Solicitando uno nuevo...");
                    Console.ResetColor();
                    break;
                }
            }
        }
    }

    private void ExecuteRegulationStep(double elapsedSeconds, DateTime nowUtc, ref int telemetrySampleCounter)
    {
        // 1. CAPTURA NATIVA WIN32 (RF-01, RF-02)
        ActiveWindowSnapshot snapshot = ActiveWindowTracker.GetActiveWindowSnapshot();
        double idleSeconds = IdleTracker.ObtenerTiempoInactivoSegundos();
        string? extractedDomain = _urlExtractor.ExtractIfBrowser(snapshot.Hwnd, snapshot.ProcessName, snapshot.WindowTitle);

        PolicyEvaluator evaluator;
        lock (_stateLock)
        {
            evaluator = _policyEvaluator;
        }

        // 2. EVALUACIÓN DE POLÍTICAS EN 5 NIVELES + CLASIFICADOR NAIVE BAYES (RN-01, RF-03, RF-04)
        var evalContext = new WindowEvaluationContext(snapshot.ProcessName, snapshot.WindowTitle, extractedDomain);
        PolicyEvaluationResult evalResult = evaluator.Evaluate(evalContext);

        WalletTickResult tickResult;
        WalletState stateSnapshot;
        bool canRequestOverdraft;

        lock (_stateLock)
        {
            // 3. REINICIO DE CICLO DIARIO SI CAMBIÓ LA FECHA (RN-06)
            DateOnly todayLocal = DateOnly.FromDateTime(DateTime.Now);
            DailyResetResult resetResult = _dailyResetPolicy.ApplyIfNewDay(_walletState, todayLocal, nowUtc);
            if (resetResult.WasResetApplied)
            {
                LocalDbContext.PersistirCicloRegulacion(_walletState, resetResult.Transaction);
            }

            // 4. ACTUALIZACIÓN TRANSACCIONAL DE BILLETERA DE TIEMPO (RN-02, RN-03, RN-04, RF-05)
            tickResult = _walletEngine.ProcessTick(
                _walletState,
                evalResult.Color,
                evalResult.Level,
                elapsedSeconds,
                idleSeconds,
                snapshot.ProcessName,
                snapshot.WindowTitle,
                nowUtc);

            // 5. PERSISTENCIA ATÓMICA EN SQLITE WAL + REGISTRO DE ZONA GRIS (RF-05, RF-12, RNF-05)
            bool isActiveGrayZone = evalResult.IsGrayZoneFallback && idleSeconds < _walletState.AfkThresholdSeconds;
            LocalDbContext.PersistirCicloRegulacion(
                _walletState,
                tickResult.Transaction,
                isActiveGrayZone,
                snapshot.ProcessName,
                snapshot.WindowTitle,
                elapsedSeconds);

            stateSnapshot = CloneState(_walletState);
            canRequestOverdraft = _walletState.IsOverdraftEnabledByTutor &&
                                  !_walletState.IsOverdraftActiveByStudent &&
                                  _walletState.BalanceSeconds > -_walletState.MaxOverdraftSeconds;
        }

        // Guardar muestra de telemetría cada 5 segundos e imprimir estado en consola
        telemetrySampleCounter++;
        if (telemetrySampleCounter >= 5)
        {
            telemetrySampleCounter = 0;
            LocalDbContext.GuardarTelemetriaRegulada(
                snapshot.WindowTitle,
                snapshot.ProcessName,
                evalResult.Color,
                evalResult.Level,
                idleSeconds);

            Console.ForegroundColor = evalResult.Color switch
            {
                ListColor.White => ConsoleColor.Green,
                ListColor.Yellow => ConsoleColor.DarkYellow,
                ListColor.Black => ConsoleColor.Cyan,
                ListColor.Red => ConsoleColor.Red,
                _ => ConsoleColor.Gray
            };

            string sign = stateSnapshot.BalanceSeconds < 0 ? "-" : "";
            TimeSpan ts = TimeSpan.FromSeconds(Math.Abs(stateSnapshot.BalanceSeconds));
            string balStr = $"{sign}{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";
            string domainTag = !string.IsNullOrEmpty(extractedDomain) ? $" [{PolicyEvaluator.ExtractCleanDomain(extractedDomain)}]" : "";
            string shortTitle = snapshot.WindowTitle.Length > 38 ? snapshot.WindowTitle[..38] + "..." : snapshot.WindowTitle;

            Console.WriteLine(
                $"[{DateTime.Now:HH:mm:ss}] [{evalResult.Color,-6} | N{(int)evalResult.Level}] {snapshot.ProcessName,-14}{domainTag} | Saldo: {balStr} ({stateSnapshot.Status}) | Idle: {idleSeconds:F0}s | \"{shortTitle}\"");
            Console.ResetColor();
        }

        // 6. NOTIFICAR A LA INTERFAZ DE BANDEJA Y SISTEMA DE ALERTAS TOAST (RF-07)
        OnStateUpdated?.Invoke(stateSnapshot, evalResult.Color, snapshot.ProcessName);

        if (tickResult.TriggeredAlert != WalletAlertType.None)
        {
            _toastService.NotifyWalletAlert(
                tickResult.TriggeredAlert,
                snapshot.ProcessName,
                stateSnapshot.PenaltyFactorP,
                stateSnapshot.MaxOverdraftSeconds,
                canRequestOverdraft);
        }

        // 7. EJECUCIÓN DE BLOQUEO GRANULAR / ENFORCEMENT (< 2s - RNF-01, RF-08, RF-09)
        if (tickResult.ShouldEnforceBlock)
        {
            if (BrowserUrlExtractor.IsBrowserProcess(snapshot.ProcessName))
            {
                _browserTabBlocker.CloseActiveOffendingTab(snapshot.Hwnd, snapshot.WindowTitle);
            }
            else
            {
                bool immediateKill = evalResult.Color == ListColor.Red;
                _processBlocker.BlockApplication(snapshot.Hwnd, snapshot.Pid, snapshot.ProcessName, immediateKill);
            }
        }
    }

    public WalletState GetCurrentWalletStateSnapshot()
    {
        lock (_stateLock)
        {
            return CloneState(_walletState);
        }
    }

    public bool ActivateStudentOverdraft()
    {
        lock (_stateLock)
        {
            bool activated = _walletEngine.TryActivateOverdraft(_walletState);
            if (activated)
            {
                LocalDbContext.PersistirCicloRegulacion(_walletState, transaction: null);
            }
            return activated;
        }
    }

    public async Task TriggerImmediateSyncAsync()
    {
        await HttpSyncClient.SincronizarDatosAsync(_centralApiUrl);
    }

    private void ReloadPoliciesFromLocalDb()
    {
        PolicyEvaluator refreshed = BuildEvaluatorFromLocalDb(_lexicalThresholdTheta);
        lock (_stateLock)
        {
            _policyEvaluator = refreshed;
        }
    }

    private void ApplyRemoteWalletParameters(RemoteWalletParametersDto dto)
    {
        lock (_stateLock)
        {
            _walletState.ConversionRateR = Math.Clamp(dto.conversion_rate_r, 0.1, 2.0);
            _walletState.PenaltyFactorP = Math.Max(1.0, dto.penalty_factor_p);
            _walletState.MaxOverdraftSeconds = Math.Max(0.0, dto.max_overdraft_seconds);
            _walletState.IsOverdraftEnabledByTutor = dto.is_overdraft_enabled_by_tutor;
            _walletState.DefaultDailyMinutes = Math.Max(1, dto.default_daily_minutes);
            _walletState.KeepAccumulatedTimeAcrossDays = dto.keep_accumulated_time_across_days;
            LocalDbContext.PersistirCicloRegulacion(_walletState, transaction: null);
        }
    }

    private void ApplyRemoteForceUnlock(double grantedSeconds, string reason)
    {
        WalletState snapshot;
        lock (_stateLock)
        {
            WalletTransaction tx = _walletEngine.ApplyRemoteTutorAdjustment(_walletState, grantedSeconds, reason);
            LocalDbContext.PersistirCicloRegulacion(_walletState, tx);
            snapshot = CloneState(_walletState);
        }

        _toastService.ShowToast(
            "Autorregulador AO — Ajuste Remoto del Tutor",
            $"{reason} ({(grantedSeconds >= 0 ? "+" : "")}{grantedSeconds / 60:F1} min). Nuevo saldo: {snapshot.BalanceSeconds / 60:F1} min.");
    }

    private static PolicyEvaluator BuildEvaluatorFromLocalDb(double thresholdTheta)
    {
        var rules = LocalDbContext.ObtenerPoliticasLocales();
        var tokens = LocalDbContext.ObtenerTokensLexicosLocales();
        var classifier = new NaiveBayesLexicalClassifier(tokens, thresholdTheta);
        return new PolicyEvaluator(rules, classifier);
    }

    private static WalletState CloneState(WalletState src)
    {
        return new WalletState
        {
            BalanceSeconds = src.BalanceSeconds,
            DefaultDailyMinutes = src.DefaultDailyMinutes,
            KeepAccumulatedTimeAcrossDays = src.KeepAccumulatedTimeAcrossDays,
            Status = src.Status,
            ConversionRateR = src.ConversionRateR,
            PenaltyFactorP = src.PenaltyFactorP,
            MaxOverdraftSeconds = src.MaxOverdraftSeconds,
            MaxBalanceSeconds = src.MaxBalanceSeconds,
            AfkThresholdSeconds = src.AfkThresholdSeconds,
            AlertThresholdSeconds = src.AlertThresholdSeconds,
            IsOverdraftEnabledByTutor = src.IsOverdraftEnabledByTutor,
            IsOverdraftActiveByStudent = src.IsOverdraftActiveByStudent,
            LastDailyResetDate = src.LastDailyResetDate,
            LastUpdatedUtc = src.LastUpdatedUtc
        };
    }
}
