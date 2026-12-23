<#
.SYNOPSIS
    Prueba Técnica 4 (Sección 4.2.4): Benchmark de latencia HTTP POST y persistencia JSONB
    para lotes de 100, 500 y 1000 registros contra el endpoint /api/telemetria.
#>
param(
    [string]$EndpointUrl = "http://localhost:5000/api/telemetria",
    [int[]]$BatchSizes = @(100, 500, 1000),
    [int]$Repetitions = 30
)

Write-Host "=== [PT-04] Benchmark de Ingesta Masiva contra $EndpointUrl ===" -ForegroundColor Cyan

$bgWindows = 1..8 | ForEach-Object {
    @{ Pid = 1000 + $_; ProcessName = "brave.exe"; Titulo = "Ventana Concurrente #$_" }
}
$bgJson = ($bgWindows | ConvertTo-Json -Compress)

foreach ($size in $BatchSizes) {
    $items = 1..$size | ForEach-Object {
        @{
            timestamp          = (Get-Date).ToUniversalTime().AddSeconds($_ * 5).ToString("yyyy-MM-dd HH:mm:ss")
            process_name       = "Code.exe"
            window_title       = "MetricsAnalyticsService.cs - Visual Studio Code"
            cpu_percentage     = 5.4
            ram_usage_mb       = 7120
            idle_seconds       = 0.0
            background_windows = $bgJson
        }
    }

    $payloadObj = @{
        mac_address      = "BENCH:00:11:22:33:44"
        device_timestamp = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        telemetry_data   = $items
    }
    $jsonBody = $payloadObj | ConvertTo-Json -Depth 5 -Compress
    $sizeKb = [Math]::Round([System.Text.Encoding]::UTF8.GetByteCount($jsonBody) / 1KB, 1)

    $latencies = @()
    for ($r = 1; $r -le $Repetitions; $r++) {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            Invoke-RestMethod -Uri $EndpointUrl -Method Post -Body $jsonBody -ContentType "application/json" | Out-Null
            $sw.Stop()
            $latencies += $sw.Elapsed.TotalMilliseconds
        } catch {
            Write-Warning "Fallo al conectar con $EndpointUrl en repetición $r`: $($_.Exception.Message)"
            break
        }
    }

    if ($latencies.Count -gt 0) {
        $avgMs = ($latencies | Measure-Object -Average).Average
        $throughput = [Math]::Round(($size / ($avgMs / 1000.0)), 0)
        Write-Host ("Lote {0,4} reg (~{1} KB) -> Latencia media (μ): {2:N1} ms | Throughput: {3} reg/s" -f $size, $sizeKb, $avgMs, $throughput) -ForegroundColor Green
    }
}
