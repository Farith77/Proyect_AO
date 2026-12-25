using System;

namespace AO.Server.Entities;

/// <summary>
/// Cuenta de usuario para control de roles Tutor / Estudiante (RF-13).
/// </summary>
public class UserAccountEntity
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>
    /// Rol del usuario: "Tutor" o "Estudiante".
    /// </summary>
    public string Role { get; set; } = "Estudiante";

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Correo electrónico (usado para login/registro con Google).
    /// </summary>
    public string? Email { get; set; }

    /// <summary>
    /// Identificador único del usuario en Google (sub).
    /// </summary>
    public string? GoogleSubject { get; set; }

    public int? FamilyId { get; set; }
    public FamilyEntity? Family { get; set; }

    /// <summary>
    /// Rol dentro de la familia: "AdminTutor" o "CoTutor". Null si no pertenece a una familia.
    /// </summary>
    public string? FamilyRole { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
