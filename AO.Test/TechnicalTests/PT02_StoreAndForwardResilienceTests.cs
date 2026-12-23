using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AO.Core.Models;
using AO.Server.DTOs.Ingestion;
using AO.Test.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace AO.Test.TechnicalTests;

/// <summary>
/// Prueba Técnica 2 (RNF-04, RNF-05, RF-05, RF-10, RF-12):
/// Evalúa la operación 100% Offline-First en SQLite WAL, la resiliencia Store-and-Forward sin pérdida de datos,
/// y la idempotencia estricta de transacciones de la Billetera de Tiempo por Guid único.
/// </summary>
public class PT02_StoreAndForwardResilienceTests
{
    private readonly ITestOutputHelper _output;

    public PT02_StoreAndForwardResilienceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact(DisplayName = "PT-02.1 (RNF-04 / RNF-05): Aislamiento offline de 60 min (720 muestras en SQLite WAL) resguarda y sincroniza el 100%")]
    public async Task ModoOffline60Minutos_Resguarda720MuestrasYSincronizaAl100PorCiento()
    {
        string tempDbPath = Path.Combine(Path.GetTempPath(), $"ao_wal_test_{Guid.NewGuid():N}.db");
        string connString = $"Data Source={tempDbPath}";

        try
        {
            using (var conn = new SqliteConnection(connString))
            {
                conn.Open();
                using (var pragmaCmd = conn.CreateCommand())
                {
                    pragmaCmd.CommandText = "PRAGMA journal_mode = WAL;";
                    string mode = (string?)pragmaCmd.ExecuteScalar() ?? "";
                    Assert.Equal("wal", mode.ToLowerInvariant());
                }

                var createCmd = conn.CreateCommand();
                createCmd.CommandText = @"
                    CREATE TABLE Local_Telemetry_Log (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Timestamp TEXT NOT NULL,
                        ProcessName TEXT NOT NULL,
                        WindowTitle TEXT,
                        EvaluatedColor INTEGER NOT NULL DEFAULT 0,
                        EvaluatedLevel INTEGER NOT NULL DEFAULT 3,
                        CpuUsage REAL NOT NULL,
                        RamUsageMB INTEGER NOT NULL,
                        IdleSeconds REAL NOT NULL,
                        BackgroundWindows TEXT,
                        IsSynced INTEGER DEFAULT 0
                    );";
                createCmd.ExecuteNonQuery();

                DateTime inicioOfflineUtc = new DateTime(2026, 10, 20, 14, 0, 0, DateTimeKind.Utc);
                using var tx = conn.BeginTransaction();
                var insertCmd = conn.CreateCommand();
                insertCmd.CommandText = @"
                    INSERT INTO Local_Telemetry_Log
                    (Timestamp, ProcessName, WindowTitle, EvaluatedColor, EvaluatedLevel, CpuUsage, RamUsageMB, IdleSeconds, BackgroundWindows, IsSynced)
                    VALUES ($ts, $proc, $title, $color, $level, $cpu, $ram, $idle, $bg, 0);";

                var pTs = insertCmd.Parameters.Add("$ts", SqliteType.Text);
                var pProc = insertCmd.Parameters.Add("$proc", SqliteType.Text);
                var pTitle = insertCmd.Parameters.Add("$title", SqliteType.Text);
                var pColor = insertCmd.Parameters.Add("$color", SqliteType.Integer);
                var pLevel = insertCmd.Parameters.Add("$level", SqliteType.Integer);
                var pCpu = insertCmd.Parameters.Add("$cpu", SqliteType.Real);
                var pRam = insertCmd.Parameters.Add("$ram", SqliteType.Integer);
                var pIdle = insertCmd.Parameters.Add("$idle", SqliteType.Real);
                var pBg = insertCmd.Parameters.Add("$bg", SqliteType.Text);

                for (int i = 0; i < 720; i++)
                {
                    bool isLeisure = i % 10 == 0;
                    pTs.Value = inicioOfflineUtc.AddSeconds(i * 5).ToString("yyyy-MM-dd HH:mm:ss");
                    pProc.Value = isLeisure ? "chrome.exe" : "Code.exe";
                    pTitle.Value = isLeisure ? "Stream en vivo - twitch.tv - Google Chrome" : "PolicyEvaluator.cs - Visual Studio Code";
                    pColor.Value = isLeisure ? (int)ListColor.Black : (int)ListColor.White;
                    pLevel.Value = isLeisure ? (int)EvaluationLevel.Level2_CompoundRule : (int)EvaluationLevel.Level3_ExactAnchor;
                    pCpu.Value = 1.1;
                    pRam.Value = 48;
                    pIdle.Value = 0.0;
                    pBg.Value = "[]";
                    insertCmd.ExecuteNonQuery();
                }
                tx.Commit();
            }

            var pendientes = new List<(int Id, TelemetryItemDto Dto)>();
            using (var conn = new SqliteConnection(connString))
            {
                conn.Open();
                var selectCmd = conn.CreateCommand();
                selectCmd.CommandText = "SELECT Id, Timestamp, ProcessName, WindowTitle, CpuUsage, RamUsageMB, IdleSeconds, BackgroundWindows, EvaluatedColor, EvaluatedLevel FROM Local_Telemetry_Log WHERE IsSynced = 0;";
                using var reader = selectCmd.ExecuteReader();
                while (reader.Read())
                {
                    pendientes.Add((
                        reader.GetInt32(0),
                        new TelemetryItemDto
                        {
                            Timestamp = reader.GetString(1),
                            ProcessName = reader.GetString(2),
                            WindowTitle = reader.GetString(3),
                            CpuPercentage = reader.GetDouble(4),
                            RamUsageMb = reader.GetInt32(5),
                            IdleSeconds = reader.GetDouble(6),
                            BackgroundWindows = reader.GetString(7),
                            EvaluatedColor = reader.GetInt32(8),
                            EvaluatedLevel = reader.GetInt32(9)
                        }));
                }
            }

            Assert.Equal(720, pendientes.Count);

            using var serverDb = new SqliteTestDatabase();
            const string macHostAlpha = "AA:BB:CC:11:22:33";

            var batchRequest = new TelemetryBatchRequest
            {
                MacAddress = macHostAlpha,
                DeviceTimestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                TelemetryData = pendientes.Select(p => p.Dto).ToList()
            };

            await serverDb.IngestionService.ProcesarLoteAsync(batchRequest);

            using (var conn = new SqliteConnection(connString))
            {
                conn.Open();
                using var tx = conn.BeginTransaction();
                var updateCmd = conn.CreateCommand();
                updateCmd.CommandText = "UPDATE Local_Telemetry_Log SET IsSynced = 1 WHERE Id = $id;";
                var pId = updateCmd.Parameters.Add("$id", SqliteType.Integer);
                foreach (var item in pendientes)
                {
                    pId.Value = item.Id;
                    updateCmd.ExecuteNonQuery();
                }
                tx.Commit();
            }

            int pendientesTrasSync;
            using (var conn = new SqliteConnection(connString))
            {
                conn.Open();
                var countCmd = conn.CreateCommand();
                countCmd.CommandText = "SELECT COUNT(*) FROM Local_Telemetry_Log WHERE IsSynced = 0;";
                pendientesTrasSync = Convert.ToInt32(countCmd.ExecuteScalar());
            }

            int registrosEnServidor = await serverDb.Context.TelemetryRecords
                .CountAsync(r => r.WorkstationId == macHostAlpha);

            _output.WriteLine($"[PT-02.1] Fase Offline WAL: 720 en SQLite | Tras reconexión: {pendientesTrasSync} pendientes, {registrosEnServidor}/720 en Servidor.");

            Assert.Equal(0, pendientesTrasSync);
            Assert.Equal(720, registrosEnServidor);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(tempDbPath)) File.Delete(tempDbPath);
        }
    }

    [Fact(DisplayName = "PT-02.2 (RF-05 / RF-10 / RF-12): Ingesta idempotente de transacciones por Guid ignora reintentos duplicados y acumula Zona Gris")]
    public async Task IngestaIdempotenteTransaccionesYZonaGris_EvitaDuplicadosAnteReintentosDeRed()
    {
        using var serverDb = new SqliteTestDatabase();
        const string mac = "AA:BB:CC:99:88:77";

        Guid txGuid1 = Guid.NewGuid();
        Guid txGuid2 = Guid.NewGuid();

        var loteSincronizacion = new TelemetryBatchRequest
        {
            MacAddress = mac,
            DeviceTimestamp = DateTime.UtcNow.ToString("O"),
            WalletBalanceSeconds = 420.0,
            WalletStatus = (int)WalletStatus.Accumulating,
            WalletTransactions =
            [
                new WalletTransactionItemDto
                {
                    TransactionId = txGuid1,
                    TimestampUtc = DateTime.UtcNow.AddMinutes(-2).ToString("O"),
                    Type = (int)TransactionType.Accumulation,
                    DeltaSeconds = 120.0,
                    BalanceAfterSeconds = 420.0,
                    ProcessName = "Code.exe",
                    WindowTitle = "TimeWalletEngine.cs",
                    AppliedColor = (int)ListColor.White,
                    AppliedLevel = (int)EvaluationLevel.Level3_ExactAnchor
                },
                new WalletTransactionItemDto
                {
                    TransactionId = txGuid2,
                    TimestampUtc = DateTime.UtcNow.AddMinutes(-1).ToString("O"),
                    Type = (int)TransactionType.Consumption,
                    DeltaSeconds = -30.0,
                    BalanceAfterSeconds = 390.0,
                    ProcessName = "chrome.exe",
                    WindowTitle = "Twitch",
                    AppliedColor = (int)ListColor.Black,
                    AppliedLevel = (int)EvaluationLevel.Level2_CompoundRule
                }
            ],
            UnknownResources =
            [
                new UnknownResourceIngestionDto
                {
                    ProcessName = "Notion.exe",
                    WindowTitle = "Apuntes de Ingeniería de Software",
                    TotalSecondsUsed = 185.0,
                    LastSeenUtc = DateTime.UtcNow.ToString("O")
                }
            ]
        };

        // Act: Enviamos el MISMO lote 2 veces seguidas (simulando un corte de red tras el primer HTTP 200)
        await serverDb.IngestionService.ProcesarLoteAsync(loteSincronizacion);
        await serverDb.IngestionService.ProcesarLoteAsync(loteSincronizacion);

        // Assert: Solo deben existir exactamente 2 transacciones y 1 recurso en la Zona Gris
        int totalTxs = await serverDb.Context.WalletTransactions.CountAsync(t => t.WorkstationId == mac);
        int totalGrayZone = await serverDb.Context.UnknownResources.CountAsync(u => u.WorkstationId == mac);
        var walletState = await serverDb.Context.WalletStates.FirstAsync(w => w.WorkstationId == mac);

        _output.WriteLine($"[PT-02.2] Transacciones tras doble envío: {totalTxs} (esperado: 2) | Recursos Zona Gris: {totalGrayZone} (esperado: 1)");

        Assert.Equal(2, totalTxs);
        Assert.Equal(1, totalGrayZone);
        Assert.Equal(420.0, walletState.BalanceSeconds);
    }
}
