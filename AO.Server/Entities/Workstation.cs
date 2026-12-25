using System;
using System.Collections.Generic;

namespace AO.Server.Entities;

public class Workstation
{
    public string MacAddress { get; set; } = string.Empty; // Llave Primaria
    public string Hostname { get; set; } = string.Empty;
    public string RolAsignado { get; set; } = string.Empty;

    /// <summary>
    /// Token único emitido al vincular la PC mediante Device Code Flow inverso (RFC 8628).
    /// </summary>
    public string? DeviceToken { get; set; }

    /// <summary>
    /// Usuario tutor que aprobó la vinculación de esta estación.
    /// </summary>
    public string? LinkedByTutor { get; set; }

    public DateTime? LinkedAtUtc { get; set; }

    /// <summary>
    /// Familia/hogar al que pertenece este dispositivo.
    /// </summary>
    public int? FamilyId { get; set; }
    public FamilyEntity? Family { get; set; }

    // Relación uno a muchos: Una PC tiene muchos registros de telemetría
    public ICollection<TelemetryRecord> TelemetryRecords { get; set; } = new List<TelemetryRecord>();
}
