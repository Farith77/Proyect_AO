using AO.Core.Models;

namespace AO.Core.Wallet;

/// <summary>
/// Tipos de alertas preventivas y de bloqueo para notificaciones Toast nativas (RF-07, Sección 1.4).
/// </summary>
public enum WalletAlertType
{
    None = 0,
    Warning5MinutesLeft = 1,
    Warning3MinutesLeft = 2,
    Warning1MinuteLeft = 3,
    EnteredOverdraft = 4,
    BlockedBalanceExhausted = 5,
    BlockedOverdraftExhausted = 6,
    BlockedRedContent = 7
}

/// <summary>
/// Resultado inmutable de un ciclo de evaluación (tick) en la Billetera de Tiempo.
/// </summary>
public sealed record WalletTickResult(
    WalletStatus NewStatus,
    double PreviousBalanceSeconds,
    double NewBalanceSeconds,
    double DeltaSeconds,
    bool ShouldEnforceBlock,
    WalletAlertType TriggeredAlert,
    WalletTransaction? Transaction);

/// <summary>
/// Motor transaccional de la Billetera de Tiempo y Economía Conductual (Sección 1.4, RN-02, RN-03, RN-04, RF-05 a RF-07).
/// </summary>
public sealed class TimeWalletEngine
{
    private const double Threshold5Min = 300.0;
    private const double Threshold3Min = 180.0;
    private const double Threshold1Min = 60.0;

    /// <summary>
    /// Procesa un ciclo de tiempo (Delta t) según el color de la ventana en primer plano y la actividad física del usuario.
    /// Actualiza el objeto <paramref name="state"/> y genera una <see cref="WalletTransaction"/> cuando el saldo cambia.
    /// </summary>
    public WalletTickResult ProcessTick(
        WalletState state,
        ListColor activeColor,
        EvaluationLevel appliedLevel,
        double elapsedSeconds,
        double idleSeconds,
        string processName = "",
        string windowTitle = "",
        DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        DateTime timestamp = nowUtc ?? DateTime.UtcNow;
        double dt = Math.Max(0.0, elapsedSeconds);
        double prevBalance = state.BalanceSeconds;
        state.LastUpdatedUtc = timestamp;

        // 1. VETO INCONDICIONAL (RED): Bloqueo inmediato sin alterar el saldo disponible (Sección 1.1)
        if (activeColor == ListColor.Red)
        {
            state.Status = WalletStatus.Blocked;
            return new WalletTickResult(
                NewStatus: WalletStatus.Blocked,
                PreviousBalanceSeconds: prevBalance,
                NewBalanceSeconds: prevBalance,
                DeltaSeconds: 0.0,
                ShouldEnforceBlock: true,
                TriggeredAlert: WalletAlertType.BlockedRedContent,
                Transaction: null);
        }

        // 2. ESTADO NEUTRO (YELLOW): Pausa acumulación y consumo manteniendo el saldo intacto
        if (activeColor == ListColor.Yellow)
        {
            state.Status = WalletStatus.Neutral;
            return new WalletTickResult(
                NewStatus: WalletStatus.Neutral,
                PreviousBalanceSeconds: prevBalance,
                NewBalanceSeconds: prevBalance,
                DeltaSeconds: 0.0,
                ShouldEnforceBlock: false,
                TriggeredAlert: WalletAlertType.None,
                Transaction: null);
        }

        // 3. ACUMULACIÓN MERITOCRÁTICA / AMORTIZACIÓN DE DEUDA (WHITE - RN-02, RN-04, IL-03)
        if (activeColor == ListColor.White)
        {
            double afkLimit = state.AfkThresholdSeconds > 0 ? state.AfkThresholdSeconds : 60.0;
            if (idleSeconds >= afkLimit || dt <= 0.0)
            {
                state.Status = idleSeconds >= afkLimit ? WalletStatus.InactiveAfk : WalletStatus.Accumulating;
                return new WalletTickResult(
                    NewStatus: state.Status,
                    PreviousBalanceSeconds: prevBalance,
                    NewBalanceSeconds: prevBalance,
                    DeltaSeconds: 0.0,
                    ShouldEnforceBlock: false,
                    TriggeredAlert: WalletAlertType.None,
                    Transaction: null);
            }

            double rateR = Math.Clamp(state.ConversionRateR, 0.1, 2.0);
            double maxBal = state.MaxBalanceSeconds > 0 ? state.MaxBalanceSeconds : 14400.0;

            double rawGain = dt * rateR;
            double newBalance = Math.Min(maxBal, prevBalance + rawGain);
            double actualDelta = newBalance - prevBalance;

            state.BalanceSeconds = newBalance;
            state.Status = WalletStatus.Accumulating;

            // Si el estudiante tenía deuda (S < 0) y ya terminó de saldarla (S >= 0),
            // se reinicia la bandera de sobregiro activo de la sesión anterior (RN-04).
            if (prevBalance < 0.0 && newBalance >= 0.0)
            {
                state.IsOverdraftActiveByStudent = false;
            }

            WalletTransaction? tx = actualDelta > 1e-6
                ? new WalletTransaction
                {
                    TransactionId = Guid.NewGuid(),
                    TimestampUtc = timestamp,
                    Type = prevBalance < 0.0 ? TransactionType.DebtAmortization : TransactionType.Accumulation,
                    DeltaSeconds = actualDelta,
                    BalanceAfterSeconds = newBalance,
                    ProcessName = processName,
                    WindowTitle = windowTitle,
                    AppliedColor = activeColor,
                    AppliedLevel = appliedLevel
                }
                : null;

            return new WalletTickResult(
                NewStatus: WalletStatus.Accumulating,
                PreviousBalanceSeconds: prevBalance,
                NewBalanceSeconds: newBalance,
                DeltaSeconds: actualDelta,
                ShouldEnforceBlock: false,
                TriggeredAlert: WalletAlertType.None,
                Transaction: tx);
        }

        // 4. CONSUMO DE OCIO Y MODO SOBREGIRO / DEUDA (BLACK - RN-03, RN-04, RF-06, RF-07)
        return ProcessBlackConsumption(state, appliedLevel, dt, prevBalance, processName, windowTitle, timestamp);
    }

    /// <summary>
    /// Permite al estudiante solicitar/activar el uso del margen de sobregiro (RF-06)
    /// siempre que el tutor lo haya habilitado y no se haya alcanzado la deuda máxima (-D_max).
    /// </summary>
    public bool TryActivateOverdraft(WalletState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (!state.IsOverdraftEnabledByTutor || state.MaxOverdraftSeconds <= 0)
        {
            return false;
        }

        if (state.BalanceSeconds <= -state.MaxOverdraftSeconds)
        {
            return false;
        }

        state.IsOverdraftActiveByStudent = true;
        return true;
    }

    /// <summary>
    /// Aplica un ajuste o desbloqueo remoto de emergencia ordenado por el tutor (RF-13).
    /// </summary>
    public WalletTransaction ApplyRemoteTutorAdjustment(
        WalletState state,
        double grantedSeconds,
        string reason = "Ajuste remoto del Tutor",
        DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        DateTime timestamp = nowUtc ?? DateTime.UtcNow;
        double prevBalance = state.BalanceSeconds;
        double maxBal = state.MaxBalanceSeconds > 0 ? state.MaxBalanceSeconds : 14400.0;
        double maxDebt = state.MaxOverdraftSeconds > 0 ? state.MaxOverdraftSeconds : 600.0;

        double newBalance = Math.Clamp(prevBalance + grantedSeconds, -maxDebt, maxBal);
        double actualDelta = newBalance - prevBalance;

        state.BalanceSeconds = newBalance;
        state.LastUpdatedUtc = timestamp;

        if (newBalance > 0)
        {
            state.IsOverdraftActiveByStudent = false;
            if (state.Status == WalletStatus.Blocked || state.Status == WalletStatus.OverdraftDebt)
            {
                state.Status = newBalance <= state.AlertThresholdSeconds
                    ? WalletStatus.GraceAlert
                    : WalletStatus.Consuming;
            }
        }

        return new WalletTransaction
        {
            TransactionId = Guid.NewGuid(),
            TimestampUtc = timestamp,
            Type = TransactionType.RemoteTutorAdjustment,
            DeltaSeconds = actualDelta,
            BalanceAfterSeconds = newBalance,
            ProcessName = "AO.Server",
            WindowTitle = reason,
            AppliedColor = ListColor.White,
            AppliedLevel = EvaluationLevel.Level3_ExactAnchor
        };
    }

    private static WalletTickResult ProcessBlackConsumption(
        WalletState state,
        EvaluationLevel appliedLevel,
        double dt,
        double prevBalance,
        string processName,
        string windowTitle,
        DateTime timestamp)
    {
        double penaltyP = Math.Max(1.0, state.PenaltyFactorP);
        double maxDebt = Math.Max(0.0, state.MaxOverdraftSeconds);
        double alertLimit = state.AlertThresholdSeconds > 0 ? state.AlertThresholdSeconds : Threshold5Min;
        bool canUseOverdraft = state.IsOverdraftEnabledByTutor && state.IsOverdraftActiveByStudent && maxDebt > 0;

        // Caso A: El usuario intenta abrir o mantener BLACK con saldo <= 0 y sin sobregiro activo (o deuda agotada)
        if (prevBalance <= 0.0 && (!canUseOverdraft || prevBalance <= -maxDebt))
        {
            state.Status = WalletStatus.Blocked;
            WalletAlertType blockAlert = prevBalance <= -maxDebt && maxDebt > 0
                ? WalletAlertType.BlockedOverdraftExhausted
                : WalletAlertType.BlockedBalanceExhausted;

            return new WalletTickResult(
                NewStatus: WalletStatus.Blocked,
                PreviousBalanceSeconds: prevBalance,
                NewBalanceSeconds: prevBalance,
                DeltaSeconds: 0.0,
                ShouldEnforceBlock: true,
                TriggeredAlert: blockAlert,
                Transaction: null);
        }

        double newBalance = prevBalance;
        TransactionType txType = prevBalance > 0 ? TransactionType.Consumption : TransactionType.OverdraftUsage;
        WalletAlertType alert = WalletAlertType.None;
        bool enforceBlock = false;

        if (prevBalance > 0.0)
        {
            if (dt <= prevBalance)
            {
                // Consumo íntegro dentro de saldo positivo (relación 1:1 - RN-03)
                newBalance = prevBalance - dt;
                alert = CheckPositiveThresholdCrossing(prevBalance, newBalance, alertLimit);

                if (newBalance <= 1e-6)
                {
                    newBalance = 0.0;
                    if (canUseOverdraft)
                    {
                        state.Status = WalletStatus.OverdraftDebt;
                        alert = WalletAlertType.EnteredOverdraft;
                    }
                    else
                    {
                        state.Status = WalletStatus.Blocked;
                        enforceBlock = true;
                        alert = WalletAlertType.BlockedBalanceExhausted;
                    }
                }
                else
                {
                    state.Status = newBalance <= alertLimit
                        ? WalletStatus.GraceAlert
                        : WalletStatus.Consuming;
                }
            }
            else
            {
                // El tick consume el resto del saldo positivo y desborda hacia 0 / sobregiro
                double overflowTime = dt - prevBalance;
                if (canUseOverdraft)
                {
                    txType = TransactionType.OverdraftUsage;
                    double penalizedDebt = overflowTime * penaltyP;
                    newBalance = Math.Max(-maxDebt, -penalizedDebt);

                    if (newBalance <= -maxDebt)
                    {
                        state.Status = WalletStatus.Blocked;
                        enforceBlock = true;
                        alert = WalletAlertType.BlockedOverdraftExhausted;
                    }
                    else
                    {
                        state.Status = WalletStatus.OverdraftDebt;
                        alert = WalletAlertType.EnteredOverdraft;
                    }
                }
                else
                {
                    newBalance = 0.0;
                    state.Status = WalletStatus.Blocked;
                    enforceBlock = true;
                    alert = WalletAlertType.BlockedBalanceExhausted;
                }
            }
        }
        else
        {
            // Caso B: Consumo en modo Sobregiro (prevBalance <= 0 y canUseOverdraft == true)
            // RN-04: Delta S_deuda = -Delta t * P
            txType = TransactionType.OverdraftUsage;
            double penalizedDelta = dt * penaltyP;
            newBalance = Math.Max(-maxDebt, prevBalance - penalizedDelta);

            if (newBalance <= -maxDebt)
            {
                newBalance = -maxDebt;
                state.Status = WalletStatus.Blocked;
                enforceBlock = true;
                alert = WalletAlertType.BlockedOverdraftExhausted;
            }
            else
            {
                state.Status = WalletStatus.OverdraftDebt;
                if (Math.Abs(prevBalance) < 1e-6 && newBalance < 0.0)
                {
                    alert = WalletAlertType.EnteredOverdraft;
                }
            }
        }

        double actualDelta = newBalance - prevBalance;
        state.BalanceSeconds = newBalance;

        WalletTransaction? tx = Math.Abs(actualDelta) > 1e-6
            ? new WalletTransaction
            {
                TransactionId = Guid.NewGuid(),
                TimestampUtc = timestamp,
                Type = txType,
                DeltaSeconds = actualDelta,
                BalanceAfterSeconds = newBalance,
                ProcessName = processName,
                WindowTitle = windowTitle,
                AppliedColor = ListColor.Black,
                AppliedLevel = appliedLevel
            }
            : null;

        return new WalletTickResult(
            NewStatus: state.Status,
            PreviousBalanceSeconds: prevBalance,
            NewBalanceSeconds: newBalance,
            DeltaSeconds: actualDelta,
            ShouldEnforceBlock: enforceBlock,
            TriggeredAlert: alert,
            Transaction: tx);
    }

    private static WalletAlertType CheckPositiveThresholdCrossing(double prev, double current, double custom5MinThreshold)
    {
        if (prev > Threshold1Min && current <= Threshold1Min && current > 0)
        {
            return WalletAlertType.Warning1MinuteLeft;
        }
        if (prev > Threshold3Min && current <= Threshold3Min && current > 0)
        {
            return WalletAlertType.Warning3MinutesLeft;
        }
        double topThreshold = Math.Max(Threshold5Min, custom5MinThreshold);
        if (prev > topThreshold && current <= topThreshold && current > 0)
        {
            return WalletAlertType.Warning5MinutesLeft;
        }
        return WalletAlertType.None;
    }
}
