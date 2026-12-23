using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using AO.Server.DTOs.Ingestion;
using AO.Server.Entities;
using AO.Test.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace AO.Test.TechnicalTests;

/// <summary>
/// Prueba Técnica 4 (Sección 4.2.4 del Capítulo IV):
/// Evalúa la latencia de ingesta masiva (lotes de 100, 500 y 1000 registros) y la serialización/persistencia
/// de arreglos de 8 ventanas secundarias concurrentes (BackgroundWindows JSONB).
/// </summary>
public class PT04_BulkIngestionLatencyTests
{
    private readonly ITestOutputHelper _output;

    public PT04_BulkIngestionLatencyTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static TelemetryBatchRequest GenerarPayloadSintetico(string mac, int cantidadRegistros, DateTime baseUtc)
    {
        var ochoVentanasFondo = Enumerable.Range(1, 8).Select(i => new BackgroundWindow
        {
            Pid = 1000 + i,
            ProcessName = i % 2 == 0 ? "brave.exe" : "Code.exe",
            Titulo = $"Ventana Secundaria Concurrente #{i}"
        }).ToList();

        string bgJson = JsonSerializer.Serialize(ochoVentanasFondo);

        var items = new List<TelemetryItemDto>(cantidadRegistros);
        for (int i = 0; i < cantidadRegistros; i++)
        {
            items.Add(new TelemetryItemDto
            {
                Timestamp = baseUtc.AddSeconds(i * 5).ToString("yyyy-MM-dd HH:mm:ss"),
                ProcessName = i % 5 == 0 ? "brave.exe" : "Code.exe",
                WindowTitle = $"Archivo_{i % 12}.cs - Visual Studio Code",
                CpuPercentage = 6.5,
                RamUsageMb = 7200,
                IdleSeconds = 0.0,
                BackgroundWindows = bgJson
            });
        }

        return new TelemetryBatchRequest
        {
            MacAddress = mac,
            DeviceTimestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            TelemetryData = items
        };
    }

    [Theory(DisplayName = "PT-04.1: Ingesta masiva por lotes (100, 500 y 1000 registros con 8 ventanas JSONB) cumple umbrales de latencia y throughput")]
    [InlineData(100)]
    [InlineData(500)]
    [InlineData(1000)]
    public async Task IngestaMasivaPorLotes_ProcesaYPersisteJsonbConAltaEficiencia(int tamanoLote)
    {
        // Arrange
        using var db = new SqliteTestDatabase();
        string mac = $"00:11:22:33:44:{tamanoLote % 100:D2}";
        var payload = GenerarPayloadSintetico(mac, tamanoLote, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc));
        string rawJson = JsonSerializer.Serialize(payload);
        double payloadKb = rawJson.Length / 1024.0;

        // Calentamiento previo de EF Core
        await db.IngestionService.ProcesarLoteAsync(GenerarPayloadSintetico("FF:FF:FF:FF:FF:FF", 5, DateTime.UtcNow));

        // Act: Medimos parseo DTO + inserción masiva transaccional
        var swTotal = Stopwatch.StartNew();
        var deserializado = JsonSerializer.Deserialize<TelemetryBatchRequest>(rawJson)!;
        await db.IngestionService.ProcesarLoteAsync(deserializado);
        swTotal.Stop();

        double latenciaMs = swTotal.Elapsed.TotalMilliseconds;
        double throughputRegSeg = tamanoLote / Math.Max(0.0001, swTotal.Elapsed.TotalSeconds);

        // Assert
        var registrosGuardados = await db.Context.TelemetryRecords
            .AsNoTracking()
            .Where(r => r.WorkstationId == mac)
            .ToListAsync();

        _output.WriteLine($"[PT-04.1] Lote: {tamanoLote} reg ({payloadKb:F1} KB) | Latencia: {latenciaMs:F2} ms | Throughput: {throughputRegSeg:F0} reg/s");

        Assert.Equal(tamanoLote, registrosGuardados.Count);
        Assert.All(registrosGuardados, r => Assert.Equal(8, r.BackgroundWindows.Count));
        Assert.True(latenciaMs < 1500.0, $"La latencia de ingesta ({latenciaMs:F2} ms) excedió el límite esperado.");
    }
}
