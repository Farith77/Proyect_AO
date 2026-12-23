namespace AO.Core.Models;

/// <summary>
/// Estado persistente de la Billetera de Tiempo y parámetros de economía conductual (Sección 1.4, RN-02 a RN-06).
/// </summary>
public class WalletState
{
    /// <summary>
    /// Saldo actual en segundos. Puede ser negativo durante el modo sobregiro (-D_max <= S <= S_max).
    /// Por defecto inicia con el tiempo diario otorgado (20 minutos = 1200 segundos).
    /// </summary>
    public double BalanceSeconds { get; set; } = 1200.0;

    /// <summary>
    /// Tiempo inicial diario por defecto en minutos (entero positivo >= 1, por defecto 20 min).
    /// </summary>
    public int DefaultDailyMinutes { get; set; } = 20;

    /// <summary>
    /// Si está activo, el tiempo acumulado positivo se conserva de un día para otro al sumar el bono diario.
    /// Por defecto está apagado (false): cada día inicia con DefaultDailyMinutes menos cualquier deuda pendiente.
    /// </summary>
    public bool KeepAccumulatedTimeAcrossDays { get; set; } = false;

    /// <summary>
    /// Estado actual dentro de la máquina de 6 estados.
    /// </summary>
    public WalletStatus Status { get; set; } = WalletStatus.Neutral;

    /// <summary>
    /// Tasa de conversión meritocrática R in [0.1, 2.0] (RN-02). Por defecto 0.5 (30s de ocio por 60s de estudio).
    /// </summary>
    public double ConversionRateR { get; set; } = 0.5;

    /// <summary>
    /// Factor de penalización de sobregiro P >= 1.0 (RN-04). Por defecto 2.0.
    /// </summary>
    public double PenaltyFactorP { get; set; } = 2.0;

    /// <summary>
    /// Tope máximo de deuda permitida en sobregiro D_max en segundos (RN-04). Por defecto 600s (10 minutos de deuda).
    /// </summary>
    public double MaxOverdraftSeconds { get; set; } = 600.0;

    /// <summary>
    /// Tope máximo de saldo positivo acumulable S_max en segundos (IL-04). Por defecto 14400s (4 horas).
    /// </summary>
    public double MaxBalanceSeconds { get; set; } = 14400.0;

    /// <summary>
    /// Umbral de inactividad física U_AFK en segundos para pausar la acumulación WHITE (RN-02). Por defecto 60s.
    /// </summary>
    public double AfkThresholdSeconds { get; set; } = 60.0;

    /// <summary>
    /// Umbral de saldo en segundos para entrar al estado GRACIA / ALERTA (Sección 1.4). Por defecto 300s (5 minutos).
    /// </summary>
    public double AlertThresholdSeconds { get; set; } = 300.0;

    /// <summary>
    /// Indica si el tutor permite al estudiante solicitar préstamos de sobregiro (RF-06).
    /// </summary>
    public bool IsOverdraftEnabledByTutor { get; set; } = true;

    /// <summary>
    /// Indica si el estudiante activó explícitamente el modo sobregiro para la sesión de ocio actual.
    /// </summary>
    public bool IsOverdraftActiveByStudent { get; set; } = false;

    /// <summary>
    /// Fecha local del último reinicio diario aplicado (RN-06).
    /// </summary>
    public DateOnly LastDailyResetDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>
    /// Marca de tiempo UTC de la última actualización de estado.
    /// </summary>
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}
