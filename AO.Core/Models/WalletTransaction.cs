namespace AO.Core.Models;

/// <summary>
/// Transacción atómica generada por cambios en la Billetera de Tiempo (RF-05, RF-10).
/// Incluye un identificador único global (Guid) para garantizar ingesta idempotente en el servidor.
/// </summary>
public class WalletTransaction
{
    /// <summary>
    /// Identificador único para idempotencia extremo a extremo (SQLite -> REST -> PostgreSQL).
    /// </summary>
    public Guid TransactionId { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Marca de tiempo UTC exacta de la transacción.
    /// </summary>
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Naturaleza de la transacción (Acumulación, Consumo, Sobregiro, Amortización, Reinicio, Ajuste Remoto).
    /// </summary>
    public TransactionType Type { get; set; }

    /// <summary>
    /// Variación neta aplicada al saldo en segundos (positiva o negativa).
    /// </summary>
    public double DeltaSeconds { get; set; }

    /// <summary>
    /// Saldo resultante en la billetera inmediatamente después de aplicar DeltaSeconds.
    /// </summary>
    public double BalanceAfterSeconds { get; set; }

    /// <summary>
    /// Nombre del ejecutable en primer plano asociado al evento.
    /// </summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>
    /// Título de la ventana activa o descripción del ajuste.
    /// </summary>
    public string WindowTitle { get; set; } = string.Empty;

    /// <summary>
    /// Color de política evaluado durante el ciclo.
    /// </summary>
    public ListColor AppliedColor { get; set; }

    /// <summary>
    /// Nivel del pipeline de evaluación que determinó el color.
    /// </summary>
    public EvaluationLevel AppliedLevel { get; set; }
}
