using System;

namespace AO.Server.DTOs.Dashboard;

public class DailySummaryDto
{
    public string MacAddress { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public double TotalActiveMinutes { get; set; }
    public double TotalIdleMinutes { get; set; }

    public double AverageCpu { get; set; }
    public double AverageRamGb { get; set; }
    public string FirstRecordTime { get; set; } = "--:--";
    public string LastRecordTime { get; set; } = "--:--";

    public int ContextSwitches { get; set; }
    public double AverageBackgroundWindows { get; set; }
    public double LongestFocusBlockMinutes { get; set; }

    // Métricas de Autorregulación y Economía Conductual (RF-13)
    public double WhiteProductiveMinutes { get; set; }
    public double YellowNeutralMinutes { get; set; }
    public double BlackLeisureMinutes { get; set; }
    public int RedBlockCount { get; set; }
    public double CurrentWalletBalanceSeconds { get; set; }
    public string CurrentWalletStatus { get; set; } = "Neutral";
    public double ConversionRateR { get; set; } = 0.5;
    public double PenaltyFactorP { get; set; } = 2.0;
}
