using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AO.Core.Models;
using AO.Server.Data;
using AO.Server.DTOs.Ingestion;
using AO.Server.Entities;
using Microsoft.EntityFrameworkCore;

namespace AO.Server.Services;

/// <summary>
/// Servicio de ingesta idempotente por lotes (RF-10):
/// Procesa registros de telemetría clasificados, estado de billetera, transacciones únicas (Guid)
/// y recursos desconocidos de la Zona Gris (Fallback YELLOW - RF-12).
/// </summary>
public class TelemetryIngestionService : ITelemetryIngestionService
{
    private const int MaxProcessNameLength = 150;
    private const int MaxWindowTitleLength = 500;

    private readonly TelemetryDbContext _context;

    public TelemetryIngestionService(TelemetryDbContext context)
    {
        _context = context;
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    public async Task ProcesarLoteAsync(TelemetryBatchRequest request)
    {
        if (request == null || string.IsNullOrWhiteSpace(request.MacAddress))
        {
            return;
        }

        bool hasTelemetry = request.TelemetryData != null && request.TelemetryData.Count > 0;
        bool hasTransactions = request.WalletTransactions != null && request.WalletTransactions.Count > 0;
        bool hasUnknowns = request.UnknownResources != null && request.UnknownResources.Count > 0;
        bool hasWalletSnapshot = request.WalletBalanceSeconds.HasValue;

        if (!hasTelemetry && !hasTransactions && !hasUnknowns && !hasWalletSnapshot)
        {
            return;
        }

        // 1. Verificar o registrar la estación de trabajo
        var workstation = await _context.Workstations
            .FirstOrDefaultAsync(w => w.MacAddress == request.MacAddress);

        if (workstation == null)
        {
            workstation = new Workstation
            {
                MacAddress = request.MacAddress,
                Hostname = "Estación AO",
                RolAsignado = "Estudiante"
            };
            _context.Workstations.Add(workstation);
        }

        // 2. Actualizar o inicializar el estado de la Billetera de Tiempo de la estación
        var walletState = await _context.WalletStates
            .FirstOrDefaultAsync(w => w.WorkstationId == workstation.MacAddress);

        if (walletState == null)
        {
            walletState = new WalletStateEntity
            {
                WorkstationId = workstation.MacAddress,
                BalanceSeconds = request.WalletBalanceSeconds ?? 1200.0,
                Status = request.WalletStatus.HasValue ? (WalletStatus)request.WalletStatus.Value : WalletStatus.Neutral,
                LastUpdatedUtc = DateTime.UtcNow
            };
            _context.WalletStates.Add(walletState);
        }
        else if (request.WalletBalanceSeconds.HasValue)
        {
            walletState.BalanceSeconds = request.WalletBalanceSeconds.Value;
            if (request.WalletStatus.HasValue)
            {
                walletState.Status = (WalletStatus)request.WalletStatus.Value;
            }
            walletState.LastUpdatedUtc = DateTime.UtcNow;
        }

        // 3. Ingestar registros de telemetría con su Color y Nivel de clasificación
        if (hasTelemetry)
        {
            var registros = new List<TelemetryRecord>(request.TelemetryData!.Count);
            foreach (var item in request.TelemetryData)
            {
                List<BackgroundWindow> backgroundWindows = new();
                if (!string.IsNullOrWhiteSpace(item.BackgroundWindows) && item.BackgroundWindows != "[]")
                {
                    try
                    {
                        backgroundWindows = JsonSerializer.Deserialize<List<BackgroundWindow>>(item.BackgroundWindows) ?? new();
                    }
                    catch
                    {
                        // Ignorar errores de parseo en background windows
                    }
                }

                if (!DateTime.TryParse(item.Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime parsedTs))
                {
                    parsedTs = DateTime.UtcNow;
                }

                registros.Add(new TelemetryRecord
                {
                    DeviceTimestamp = DateTime.SpecifyKind(parsedTs, DateTimeKind.Utc),
                    ProcessName = Truncate(item.ProcessName, MaxProcessNameLength),
                    WindowTitle = Truncate(item.WindowTitle, MaxWindowTitleLength),
                    CpuPercentage = item.CpuPercentage,
                    RamUsageMb = item.RamUsageMb,
                    IdleSeconds = item.IdleSeconds,
                    EvaluatedColor = Enum.IsDefined(typeof(ListColor), item.EvaluatedColor)
                        ? (ListColor)item.EvaluatedColor
                        : ListColor.Yellow,
                    EvaluatedLevel = Enum.IsDefined(typeof(EvaluationLevel), item.EvaluatedLevel)
                        ? (EvaluationLevel)item.EvaluatedLevel
                        : EvaluationLevel.Level5_DefaultFallback,
                    BackgroundWindows = backgroundWindows,
                    WorkstationId = workstation.MacAddress
                });
            }

            _context.TelemetryRecords.AddRange(registros);
        }

        // 4. Ingestar Transacciones de Billetera de forma IDEMPOTENTE por TransactionId (Guid) (RF-05, RF-10)
        if (hasTransactions)
        {
            var incomingGuids = request.WalletTransactions!
                .Where(t => t.TransactionId != Guid.Empty)
                .Select(t => t.TransactionId)
                .Distinct()
                .ToList();

            if (incomingGuids.Count > 0)
            {
                var existingGuids = await _context.WalletTransactions
                    .AsNoTracking()
                    .Where(t => incomingGuids.Contains(t.TransactionId))
                    .Select(t => t.TransactionId)
                    .ToHashSetAsync();

                foreach (var txDto in request.WalletTransactions!.DistinctBy(t => t.TransactionId))
                {
                    if (txDto.TransactionId == Guid.Empty || existingGuids.Contains(txDto.TransactionId))
                    {
                        continue; // Idempotencia: ya fue procesada previamente
                    }

                    if (!DateTime.TryParse(txDto.TimestampUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime txTime))
                    {
                        txTime = DateTime.UtcNow;
                    }

                    _context.WalletTransactions.Add(new WalletTransactionEntity
                    {
                        TransactionId = txDto.TransactionId,
                        WorkstationId = workstation.MacAddress,
                        TimestampUtc = DateTime.SpecifyKind(txTime, DateTimeKind.Utc),
                        Type = (TransactionType)txDto.Type,
                        DeltaSeconds = txDto.DeltaSeconds,
                        BalanceAfterSeconds = txDto.BalanceAfterSeconds,
                        ProcessName = Truncate(txDto.ProcessName, MaxProcessNameLength),
                        WindowTitle = Truncate(txDto.WindowTitle, MaxWindowTitleLength),
                        AppliedColor = (ListColor)txDto.AppliedColor,
                        AppliedLevel = (EvaluationLevel)txDto.AppliedLevel
                    });
                }
            }
        }

        // 5. Ingestar y acumular recursos desconocidos de la Zona Gris (Nivel 5 Fallback YELLOW - RF-12)
        if (hasUnknowns)
        {
            foreach (var unk in request.UnknownResources!)
            {
                if (string.IsNullOrWhiteSpace(unk.ProcessName) || string.IsNullOrWhiteSpace(unk.WindowTitle))
                {
                    continue;
                }

                string processName = Truncate(unk.ProcessName, MaxProcessNameLength);
                string windowTitle = Truncate(unk.WindowTitle, MaxWindowTitleLength);

                var existingUnk = await _context.UnknownResources
                    .FirstOrDefaultAsync(u =>
                        u.WorkstationId == workstation.MacAddress &&
                        u.ProcessName == processName &&
                        u.WindowTitle == windowTitle);

                if (existingUnk == null)
                {
                    _context.UnknownResources.Add(new UnknownResourceEntity
                    {
                        WorkstationId = workstation.MacAddress,
                        ProcessName = processName,
                        WindowTitle = windowTitle,
                        TotalSecondsUsed = Math.Max(1.0, unk.TotalSecondsUsed),
                        LastSeenUtc = DateTime.UtcNow,
                        IsResolved = false
                    });
                }
                else
                {
                    existingUnk.TotalSecondsUsed = Math.Max(existingUnk.TotalSecondsUsed, unk.TotalSecondsUsed);
                    existingUnk.LastSeenUtc = DateTime.UtcNow;
                }
            }
        }

        await _context.SaveChangesAsync();
    }
}
