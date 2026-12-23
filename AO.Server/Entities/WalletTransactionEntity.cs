using System;
using AO.Core.Models;

namespace AO.Server.Entities;

/// <summary>
/// Registro histórico de transacciones de la Billetera de Tiempo en PostgreSQL (RF-05, RF-10).
/// Posee un índice único sobre TransactionId (Guid) para garantizar ingesta idempotente ante reintentos de red.
/// </summary>
public class WalletTransactionEntity
{
    public long Id { get; set; }

    /// <summary>
    /// Identificador único generado en el agente para idempotencia.
    /// </summary>
    public Guid TransactionId { get; set; }

    public string WorkstationId { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; }
    public TransactionType Type { get; set; }
    public double DeltaSeconds { get; set; }
    public double BalanceAfterSeconds { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public ListColor AppliedColor { get; set; }
    public EvaluationLevel AppliedLevel { get; set; }
}
