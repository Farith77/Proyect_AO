using System;
using System.Collections.Generic;
using AO.Core.Models;

namespace AO.Server.Entities;

public class TelemetryRecord
{
    public long Id { get; set; }
    public DateTime DeviceTimestamp { get; set; }

    public string ProcessName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public double CpuPercentage { get; set; }
    public int RamUsageMb { get; set; }
    public double IdleSeconds { get; set; }

    /// <summary>
    /// Color asignado por el motor de políticas en el agente (WHITE, YELLOW, BLACK, RED).
    /// </summary>
    public ListColor EvaluatedColor { get; set; } = ListColor.Yellow;

    /// <summary>
    /// Nivel de la cascada (1 a 5) que determinó la clasificación.
    /// </summary>
    public EvaluationLevel EvaluatedLevel { get; set; } = EvaluationLevel.Level5_DefaultFallback;

    // Lista que se guardará como JSONB
    public List<BackgroundWindow> BackgroundWindows { get; set; } = new();

    // Llave Foránea hacia Workstation
    public string WorkstationId { get; set; } = string.Empty;
    public Workstation Workstation { get; set; } = null!;
}
