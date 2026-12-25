using System;
using AO.Core.Models;

namespace AO.Server.Entities;

/// <summary>
/// Entidad persistente en PostgreSQL para el catálogo centralizado de políticas (IL-01, RF-11).
/// </summary>
public class PolicyRuleEntity
{
    public int Id { get; set; }
    public ListColor Color { get; set; }
    public MatchScope Scope { get; set; }
    public string? ProcessName { get; set; }
    public string? Pattern { get; set; }
    public int Priority { get; set; } = 0;
    public bool IsEnabled { get; set; } = true;
    public string? Description { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Familia/hogar dueño de esta regla. Null = plantilla global (compatibilidad).
    /// </summary>
    public int? FamilyId { get; set; }

    public PolicyRule ToDomainModel() => new()
    {
        Id = Id,
        Color = Color,
        Scope = Scope,
        ProcessName = ProcessName,
        Pattern = Pattern,
        Priority = Priority,
        IsEnabled = IsEnabled,
        Description = Description
    };
}
