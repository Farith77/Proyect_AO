<#
.SYNOPSIS
    Prueba Técnica 3 (Sección 4.2.3): Inyección automatizada de fallos (taskkill /F)
    para medir el Tiempo Medio de Recuperación (MTTR) del servicio Watchdog en Sesión 0.
#>
param(
    [string]$AgentProcessName = "AO.Agent",
    [int]$Trials = 10,
    [int]$DelayBetweenTrialsSeconds = 15,
    [string]$OutputCsv = ".\watchdog_mttr_results.csv"
)

Write-Host "=== [PT-03] Iniciando $Trials ensayos de inyección de fallos para medir MTTR del Watchdog ===" -ForegroundColor Cyan
$results = @()

for ($t = 1; $t -le $Trials; $t++) {
    $proc = Get-Process -Name $AgentProcessName -ErrorAction SilentlyContinue
    if (-not $proc) {
        Write-Warning "Ensayo #$t`: El agente no está activo antes de la prueba. Esperando a que el Watchdog lo inicie..."
        while (-not (Get-Process -Name $AgentProcessName -ErrorAction SilentlyContinue)) {
            Start-Sleep -Milliseconds 200
        }
    }

    Write-Host "Ensayo #$t`: Terminando forzadamente '$AgentProcessName.exe'..." -ForegroundColor Yellow
    taskkill /F /IM "$AgentProcessName.exe" | Out-Null
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    while (-not (Get-Process -Name $AgentProcessName -ErrorAction SilentlyContinue)) {
        Start-Sleep -Milliseconds 100
        if ($sw.Elapsed.TotalSeconds -gt 30) {
            Write-Error "Timeout (>30s) esperando reactivación por parte del servicio Watchdog."
            break
        }
    }
    $sw.Stop()
    $recoverySec = [Math]::Round($sw.Elapsed.TotalSeconds, 2)
    Write-Host "  -> Agente reactivado en Sesión Interactiva en $recoverySec s" -ForegroundColor Green

    $results += [PSCustomObject]@{
        Ensayo               = $t
        CausaFallo           = "Terminación Forzada (taskkill /F)"
        TiempoReactivacionS  = $recoverySec
        Timestamp            = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
    }

    if ($t -lt $Trials) {
        Start-Sleep -Seconds $DelayBetweenTrialsSeconds
    }
}

if ($results.Count -gt 0) {
    $results | Export-Csv -Path $OutputCsv -NoTypeInformation -Encoding UTF8
    $avgMttr = ($results | Measure-Object -Property TiempoReactivacionS -Average).Average
    Write-Host ("`n[RESULTADO PT-03 / RNF-03 (< 3.0s)] MTTR Promedio tras {0} ensayos: {1:N2} s" -f $results.Count, $avgMttr) -ForegroundColor Cyan
}
