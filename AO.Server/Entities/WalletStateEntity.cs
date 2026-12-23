using System;
using AO.Core.Models;

namespace AO.Server.Entities;

/// <summary>
/// Estado sincronizado y configuración económica de la Billetera de Tiempo por estación de trabajo (RF-05, RF-06, RF-13).
/// </summary>
public class WalletStateEntity
{
    /// <summary>
    /// MAC Address de la estación de trabajo (Llave Primaria y Foránea).
    /// </summary>
    public string WorkstationId { get; set; } = string.Empty;

    public double BalanceSeconds { get; set; } = 1200.0;
    public int DefaultDailyMinutes { get; set; } = 20;
    public bool KeepAccumulatedTimeAcrossDays { get; set; } = false;
    public WalletStatus Status { get; set; } = WalletStatus.Neutral;

    /// <summary>
    /// Tasa de intercambio meritocrática R in [0.1, 2.0] (RN-02).
    /// </summary>
    public double ConversionRateR { get; set; } = 0.5;

    /// <summary>
    /// Factor de penalización de sobregiro P >= 1.0 (RN-04).
    /// </summary>
    public double PenaltyFactorP { get; set; } = 2.0;

    /// <summary>
    /// Deuda máxima permitida en sobregiro D_max en segundos (RN-04).
    /// </summary>
    public double MaxOverdraftSeconds { get; set; } = 600.0;

    /// <summary>
    /// Habilitación del modo sobregiro por parte del Tutor (RF-06).
    /// </summary>
    public bool IsOverdraftEnabledByTutor { get; set; } = true;

    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}
