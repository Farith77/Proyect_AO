namespace AO.Core.Models;

/// <summary>
/// Representa una regla dentro del catálogo unificado de políticas (IL-01, RF-03).
/// </summary>
public class PolicyRule
{
    public int Id { get; set; }

    /// <summary>
    /// Estado asignado por la regla (WHITE, YELLOW, BLACK, RED).
    /// </summary>
    public ListColor Color { get; set; }

    /// <summary>
    /// Alcance de evaluación (Process, Domain, Compound).
    /// </summary>
    public MatchScope Scope { get; set; }

    /// <summary>
    /// Nombre del proceso ejecutable (ej. "code.exe", "chrome.exe").
    /// Requerido para MatchScope.Process y MatchScope.Compound.
    /// </summary>
    public string? ProcessName { get; set; }

    /// <summary>
    /// Dominio exacto (para MatchScope.Domain) o patrón con comodines *texto* sobre título/URL
    /// (para MatchScope.Compound o vetos globales de título en Nivel 1).
    /// </summary>
    public string? Pattern { get; set; }

    /// <summary>
    /// Prioridad explícita para desempate determinista en reglas compuestas (mayor valor = mayor prioridad).
    /// </summary>
    public int Priority { get; set; } = 0;

    /// <summary>
    /// Indica si la regla se encuentra activa.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Descripción o etiqueta opcional asignada por el tutor.
    /// </summary>
    public string? Description { get; set; }
}
