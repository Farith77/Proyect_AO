<#
.SYNOPSIS
    Prueba Técnica 2 (Sección 4.2.2): Validación del patrón Store-and-Forward en SQLite
    ante desconexión inducida de la interfaz de red.
.NOTES
    Requiere ejecución como Administrador si se utiliza -ToggleNetworkAdapter.
#>
param(
    [string]$InterfaceName = "Ethernet",
    [int]$OfflineMinutes = 60,
    [switch]$ToggleNetworkAdapter
)

$dbPath = Join-Path $env:LOCALAPPDATA "MonitorProductividad\telemetria_local.db"
Write-Host "=== [PT-02] Auditoría de Resiliencia Store-and-Forward ===" -ForegroundColor Cyan
Write-Host "Base de datos SQLite local: $dbPath"

if ($ToggleNetworkAdapter) {
    Write-Host "[FASE OFFLINE] Deshabilitando interfaz '$InterfaceName' por $OfflineMinutes minutos..." -ForegroundColor Yellow
    netsh interface set interface "$InterfaceName" disable
    Start-Sleep -Seconds ($OfflineMinutes * 60)
    Write-Host "[FASE ONLINE] Rehabilitando interfaz '$InterfaceName'..." -ForegroundColor Green
    netsh interface set interface "$InterfaceName" enable
} else {
    Write-Host "Modo simulación segura (sin cortar adaptador físico). Use -ToggleNetworkAdapter como Administrador para corte real." -ForegroundColor Gray
}
