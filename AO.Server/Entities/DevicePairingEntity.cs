using System;

namespace AO.Server.Entities;

/// <summary>
/// Solicitud temporal de vinculación de dispositivo (Device Code Flow inverso).
/// </summary>
public class DevicePairingEntity
{
    public int Id { get; set; }

    /// <summary>
    /// Código corto legible mostrado en la PC (ej. "A7K9-M2").
    /// </summary>
    public string PairingCode { get; set; } = string.Empty;

    public string MacAddress { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;

    /// <summary>
    /// Estado: "pending", "approved" o "expired".
    /// </summary>
    public string Status { get; set; } = "pending";

    public string? StudentProfile { get; set; }
    public string? ApprovedByTutor { get; set; }
    public string? IssuedDeviceToken { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddMinutes(10);
    public DateTime? ApprovedAtUtc { get; set; }
}
