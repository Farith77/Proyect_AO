using AO.Core.Models;
using AO.Core.Wallet;
using Xunit;

namespace AO.Test.CoreTests;

public class TimeWalletEngineTests
{
    [Fact(DisplayName = "RN-02 y IL-03: Acumulación meritocrática en WHITE con tasa R y pausa automática por AFK")]
    public void ProcessTick_WhiteAccumulationAndAfkPause()
    {
        var engine = new TimeWalletEngine();
        var state = new WalletState
        {
            BalanceSeconds = 0,
            ConversionRateR = 0.5,
            AfkThresholdSeconds = 60.0
        };

        // 1. Usuario activo (Idle = 5s < 60s) durante 120 segundos en WHITE -> Acumula 120 * 0.5 = 60s
        var tick1 = engine.ProcessTick(state, ListColor.White, EvaluationLevel.Level3_ExactAnchor, elapsedSeconds: 120, idleSeconds: 5, "Code.exe", "AO.Core");

        Assert.Equal(WalletStatus.Accumulating, tick1.NewStatus);
        Assert.Equal(60.0, tick1.NewBalanceSeconds);
        Assert.NotNull(tick1.Transaction);
        Assert.Equal(TransactionType.Accumulation, tick1.Transaction!.Type);
        Assert.NotEqual(Guid.Empty, tick1.Transaction.TransactionId);

        // 2. Usuario inactivo (Idle = 65s >= 60s) en ventana WHITE -> Pausa acumulación (AFK)
        var tick2 = engine.ProcessTick(state, ListColor.White, EvaluationLevel.Level3_ExactAnchor, elapsedSeconds: 60, idleSeconds: 65, "Code.exe", "AO.Core");

        Assert.Equal(WalletStatus.InactiveAfk, tick2.NewStatus);
        Assert.Equal(60.0, tick2.NewBalanceSeconds);
        Assert.Equal(0.0, tick2.DeltaSeconds);
        Assert.Null(tick2.Transaction);
    }

    [Fact(DisplayName = "RN-03 y RF-07: Consumo continuo en BLACK (incluso sin input), alertas 5/3/1 min y bloqueo al llegar a 0 sin sobregiro")]
    public void ProcessTick_BlackConsumptionAlertsAndBlockWithoutOverdraft()
    {
        var engine = new TimeWalletEngine();
        var state = new WalletState
        {
            BalanceSeconds = 305.0,
            IsOverdraftEnabledByTutor = true,
            IsOverdraftActiveByStudent = false
        };

        // Cruza umbral de 5 minutos (305s -> 295s), incluso con idleSeconds = 120s (viendo un video pasivamente)
        var tick5m = engine.ProcessTick(state, ListColor.Black, EvaluationLevel.Level2_CompoundRule, elapsedSeconds: 10, idleSeconds: 120);
        Assert.Equal(WalletStatus.GraceAlert, tick5m.NewStatus);
        Assert.Equal(WalletAlertType.Warning5MinutesLeft, tick5m.TriggeredAlert);
        Assert.Equal(295.0, state.BalanceSeconds);

        // Cruza umbral de 3 minutos (295s -> 175s)
        var tick3m = engine.ProcessTick(state, ListColor.Black, EvaluationLevel.Level2_CompoundRule, elapsedSeconds: 120, idleSeconds: 240);
        Assert.Equal(WalletAlertType.Warning3MinutesLeft, tick3m.TriggeredAlert);
        Assert.Equal(175.0, state.BalanceSeconds);

        // Cruza umbral de 1 minuto (175s -> 55s)
        var tick1m = engine.ProcessTick(state, ListColor.Black, EvaluationLevel.Level2_CompoundRule, elapsedSeconds: 120, idleSeconds: 360);
        Assert.Equal(WalletAlertType.Warning1MinuteLeft, tick1m.TriggeredAlert);
        Assert.Equal(55.0, state.BalanceSeconds);

        // Se agota el saldo restante (55s -> 0s) sin haber activado sobregiro -> BLOQUEADO
        var tickZero = engine.ProcessTick(state, ListColor.Black, EvaluationLevel.Level2_CompoundRule, elapsedSeconds: 55, idleSeconds: 0);
        Assert.Equal(WalletStatus.Blocked, tickZero.NewStatus);
        Assert.True(tickZero.ShouldEnforceBlock);
        Assert.Equal(WalletAlertType.BlockedBalanceExhausted, tickZero.TriggeredAlert);
        Assert.Equal(0.0, state.BalanceSeconds);
    }

    [Fact(DisplayName = "RN-04 y RF-06: Sobregiro con factor de penalización P=2.0, bloqueo en -D_max y amortización de deuda en WHITE")]
    public void ProcessTick_OverdraftPenaltyAndDebtAmortization()
    {
        var engine = new TimeWalletEngine();
        var state = new WalletState
        {
            BalanceSeconds = 0.0,
            ConversionRateR = 0.5,
            PenaltyFactorP = 2.0,
            MaxOverdraftSeconds = 600.0, // Tope de deuda: -600s (10 min)
            IsOverdraftEnabledByTutor = true,
            IsOverdraftActiveByStudent = false
        };

        // El estudiante activa el préstamo de emergencia
        bool activated = engine.TryActivateOverdraft(state);
        Assert.True(activated);

        // Consume 150s de ocio en sobregiro -> Con P=2.0 genera -300s de deuda
        var overdraftTick = engine.ProcessTick(state, ListColor.Black, EvaluationLevel.Level3_ExactAnchor, elapsedSeconds: 150, idleSeconds: 0, "Steam.exe");
        Assert.Equal(WalletStatus.OverdraftDebt, overdraftTick.NewStatus);
        Assert.False(overdraftTick.ShouldEnforceBlock);
        Assert.Equal(-300.0, state.BalanceSeconds);
        Assert.Equal(TransactionType.OverdraftUsage, overdraftTick.Transaction!.Type);

        // Consume otros 150s de ocio -> Llega al tope de deuda -600s (-D_max) y ejecuta bloqueo
        var limitTick = engine.ProcessTick(state, ListColor.Black, EvaluationLevel.Level3_ExactAnchor, elapsedSeconds: 150, idleSeconds: 0, "Steam.exe");
        Assert.Equal(WalletStatus.Blocked, limitTick.NewStatus);
        Assert.True(limitTick.ShouldEnforceBlock);
        Assert.Equal(WalletAlertType.BlockedOverdraftExhausted, limitTick.TriggeredAlert);
        Assert.Equal(-600.0, state.BalanceSeconds);

        // Ahora estudia en WHITE durante 1200s activos con R=0.5 -> +600s que amortizan la deuda hasta llegar a 0
        var amortizeTick = engine.ProcessTick(state, ListColor.White, EvaluationLevel.Level3_ExactAnchor, elapsedSeconds: 1200, idleSeconds: 0, "Code.exe");
        Assert.Equal(WalletStatus.Accumulating, amortizeTick.NewStatus);
        Assert.Equal(0.0, state.BalanceSeconds);
        Assert.Equal(TransactionType.DebtAmortization, amortizeTick.Transaction!.Type);
        Assert.False(state.IsOverdraftActiveByStudent); // Se reinició la bandera al saldar la deuda
    }

    [Fact(DisplayName = "RN-06: Ciclo diario otorga 20 min por defecto, cobra deuda pendiente y respeta el switch de mantener saldo acumulado")]
    public void DailyResetPolicy_Default20MinAndKeepAccumulatedSwitch()
    {
        var today = new DateOnly(2026, 11, 22);
        var tomorrow = today.AddDays(1);
        var policy = new DailyResetPolicy();

        // Caso 1: Switch apagado (por defecto) y saldo positivo sobrante (3600s) -> Reinicia a 20 min (1200s)
        var positiveStateOff = new WalletState
        {
            BalanceSeconds = 3600.0,
            DefaultDailyMinutes = 20,
            KeepAccumulatedTimeAcrossDays = false,
            LastDailyResetDate = today
        };

        var resOff = policy.ApplyIfNewDay(positiveStateOff, tomorrow);
        Assert.True(resOff.WasResetApplied);
        Assert.Equal(1200.0, positiveStateOff.BalanceSeconds);
        Assert.NotNull(resOff.Transaction);
        Assert.Equal(TransactionType.DailyReset, resOff.Transaction!.Type);

        // Caso 2: Switch encendido y saldo positivo sobrante (600s = 10 min) -> Mantiene los 10 min y suma los 20 min (1800s = 30 min)
        var positiveStateOn = new WalletState
        {
            BalanceSeconds = 600.0,
            DefaultDailyMinutes = 20,
            KeepAccumulatedTimeAcrossDays = true,
            LastDailyResetDate = today
        };

        var resOn = policy.ApplyIfNewDay(positiveStateOn, tomorrow);
        Assert.True(resOn.WasResetApplied);
        Assert.Equal(1800.0, positiveStateOn.BalanceSeconds);

        // Caso 3: Con deuda (-450s = -7.5 min) -> Se cobra de los 20 min diarios (1200 - 450 = 750s)
        var debtState = new WalletState
        {
            BalanceSeconds = -450.0,
            DefaultDailyMinutes = 20,
            KeepAccumulatedTimeAcrossDays = false,
            IsOverdraftActiveByStudent = true,
            LastDailyResetDate = today
        };

        var resDebt = policy.ApplyIfNewDay(debtState, tomorrow);
        Assert.True(resDebt.WasResetApplied);
        Assert.Equal(750.0, debtState.BalanceSeconds);
        Assert.False(debtState.IsOverdraftActiveByStudent);
        Assert.NotNull(resDebt.Transaction);
    }
}
