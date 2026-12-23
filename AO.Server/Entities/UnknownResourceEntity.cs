using System;
using AO.Core.Models;

namespace AO.Server.Entities;

/// <summary>
/// Recurso no catalogado detectado bajo Nivel 5 (Fallback YELLOW) para la Bandeja de Revisión de Zona Gris (RF-12).
/// </summary>
public class UnknownResourceEntity
{
    public int Id { get; set; }
    public string WorkstationId { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;

    /// <summary>
    /// Tiempo acumulado de uso en segundos (permite ordenar la Zona Gris por impacto según RF-12).
    /// </summary>
    public double TotalSecondsUsed { get; set; }

    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Indica si el Tutor ya catalogó este recurso.
    /// </summary>
    public bool IsResolved { get; set; } = false;

    public ListColor? AssignedColor { get; set; }
}
