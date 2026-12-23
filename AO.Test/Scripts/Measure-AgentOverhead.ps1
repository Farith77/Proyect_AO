<#
.SYNOPSIS
    Prueba Técnica 1 (Sección 4.2.1): Muestreo automatizado de sobrecarga en CPU (%) y Memoria RAM (MB)
    del proceso AO.Agent mediante contadores nativos de Windows.
#>
param(
    [string]$ProcessName = "AO.Agent",
    [int]$DurationSeconds = 300,
    [int]$SampleIntervalSeconds = 1,
    [string]$OutputCsv = ".\agent_overhead_metrics.csv"
)

$ErrorActionPreference = "Stop"
$logicalCores = [Environment]::ProcessorCount
$results = @()

Write-Host "=== [PT-01] Iniciando muestreo de contadores para '$ProcessName' durante $DurationSeconds s ===" -ForegroundColor Cyan

for ($i = 1; $i -le $DurationSeconds; $i += $SampleIntervalSeconds) {
    $proc = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue
    if (-not $proc) {
        Write-Warning "El proceso '$ProcessName' no está en ejecución. Esperando..."
        Start-Sleep -Seconds $SampleIntervalSeconds
        continue
    }

    $cpuCounter = Get-Counter "\Process($ProcessName)\% Processor Time" -ErrorAction SilentlyContinue
    $memCounter = Get-Counter "\Process($ProcessName)\Working Set - Private" -ErrorAction SilentlyContinue

    $cpuNormalized = if ($cpuCounter) { [Math]::Round(($cpuCounter.CounterSamples[0].CookedValue / $logicalCores), 2) } else { 0.0 }
    $ramMb = if ($memCounter) { [Math]::Round(($memCounter.CounterSamples[0].CookedValue / 1MB), 2) } else { [Math]::Round(($proc.WorkingSet64 / 1MB), 2) }

    $row = [PSCustomObject]@{
        Sample    = $i
        Timestamp = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
        CpuPct    = $cpuNormalized
        RamMb     = $ramMb
    }
    $results += $row
    Start-Sleep -Seconds $SampleIntervalSeconds
}

if ($results.Count -gt 0) {
    $results | Export-Csv -Path $OutputCsv -NoTypeInformation -Encoding UTF8
    $cpuStats = $results | Measure-Object -Property CpuPct -Minimum -Maximum -Average -StandardDeviation
    $ramStats = $results | Measure-Object -Property RamMb -Minimum -Maximum -Average -StandardDeviation

    Write-Host "`n--- Resumen Estadístico (RNF-02: CPU < 2%, RAM < 65 MB) ---" -ForegroundColor Green
    Write-Host ("Uso de CPU (%)  -> Min: {0:N2}% | Promedio (μ): {1:N2}% | σ: ±{2:N2}% | Max: {3:N2}%" -f $cpuStats.Minimum, $cpuStats.Average, $cpuStats.StandardDeviation, $cpuStats.Maximum)
    Write-Host ("Memoria RAM (MB)-> Min: {0:N2} MB | Promedio (μ): {1:N2} MB | σ: ±{2:N2} MB | Max: {3:N2} MB" -f $ramStats.Minimum, $ramStats.Average, $ramStats.StandardDeviation, $ramStats.Maximum)
    Write-Host "Archivo exportado en: $OutputCsv"
}
