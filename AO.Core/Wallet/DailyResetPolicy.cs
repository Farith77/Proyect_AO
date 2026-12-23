using AO.Core.Models;

namespace AO.Core.Wallet;

/// <summary>
/// Resultado de la evaluación de reinicio de ciclo diario (RN-06).
/// </summary>
public sealed record DailyResetResult(
    bool WasResetApplied,
    double PreviousBalanceSeconds,
    double NewBalanceSeconds,
    WalletTransaction? Transaction);

/// <summary>
/// Implementa el ciclo diario de saldo (RN-06):
/// - Otorga el tiempo inicial diario por defecto (DefaultDailyMinutes, por defecto 20 min).
/// - Si existe deuda pendiente (S &lt; 0), se cobra descontándola de ese tiempo diario.
/// - Si KeepAccumulatedTimeAcrossDays está apagado (por defecto), el saldo positivo sobrante del día anterior expira.
/// - Si KeepAccumulatedTimeAcrossDays está encendido, el saldo acumulado positivo se conserva y se suma al nuevo día.
/// </summary>
public sealed class DailyResetPolicy
{
    public DailyResetMode Mode { get; }
    public double MaxRolloverSeconds { get; }

    public DailyResetPolicy(DailyResetMode mode = DailyResetMode.TotalExpiration, double maxRolloverSeconds = 1800.0)
    {
        Mode = mode;
        MaxRolloverSeconds = Math.Max(0.0, maxRolloverSeconds);
    }

    /// <summary>
    /// Evalúa si corresponde ejecutar el reinicio diario comparando <paramref name="currentLocalDate"/>
    /// contra <see cref="WalletState.LastDailyResetDate"/>.
    /// </summary>
    public DailyResetResult ApplyIfNewDay(
        WalletState state,
        DateOnly currentLocalDate,
        DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (currentLocalDate <= state.LastDailyResetDate)
        {
            return new DailyResetResult(
                WasResetApplied: false,
                PreviousBalanceSeconds: state.BalanceSeconds,
                NewBalanceSeconds: state.BalanceSeconds,
                Transaction: null);
        }

        DateTime timestamp = nowUtc ?? DateTime.UtcNow;
        double prevBalance = state.BalanceSeconds;
        double dailyGrantSeconds = Math.Max(1, state.DefaultDailyMinutes) * 60.0;
        double maxBal = state.MaxBalanceSeconds > 0 ? state.MaxBalanceSeconds : 14400.0;
        double maxDebt = state.MaxOverdraftSeconds > 0 ? state.MaxOverdraftSeconds : 600.0;

        double newBalance;
        if (state.KeepAccumulatedTimeAcrossDays)
        {
            // Mantiene el saldo acumulado positivo (o cobra deuda si prevBalance < 0) y suma el tiempo diario
            newBalance = Math.Clamp(prevBalance + dailyGrantSeconds, -maxDebt, maxBal);
        }
        else
        {
            // Por defecto (switch apagado): inicia el día con DefaultDailyMinutes; si hay deuda, se cobra de ahí
            newBalance = prevBalance < 0.0
                ? Math.Clamp(dailyGrantSeconds + prevBalance, -maxDebt, maxBal)
                : dailyGrantSeconds;
        }

        if (prevBalance < 0.0)
        {
            state.IsOverdraftActiveByStudent = false;
        }

        if (newBalance > 0.0 && (state.Status == WalletStatus.Blocked || state.Status == WalletStatus.OverdraftDebt))
        {
            state.Status = WalletStatus.Neutral;
        }

        double delta = newBalance - prevBalance;
        state.BalanceSeconds = newBalance;
        state.LastDailyResetDate = currentLocalDate;
        state.LastUpdatedUtc = timestamp;

        WalletTransaction? tx = Math.Abs(delta) > 1e-6
            ? new WalletTransaction
            {
                TransactionId = Guid.NewGuid(),
                TimestampUtc = timestamp,
                Type = TransactionType.DailyReset,
                DeltaSeconds = delta,
                BalanceAfterSeconds = newBalance,
                ProcessName = "AO.Core.DailyResetPolicy",
                WindowTitle = $"Inicio de día ({state.DefaultDailyMinutes} min base) - {currentLocalDate:yyyy-MM-dd}",
                AppliedColor = ListColor.Yellow,
                AppliedLevel = EvaluationLevel.Level3_ExactAnchor
            }
            : null;

        return new DailyResetResult(
            WasResetApplied: true,
            PreviousBalanceSeconds: prevBalance,
            NewBalanceSeconds: newBalance,
            Transaction: tx);
    }
}
