#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$PurgeData,
    [ValidateSet('web', 'grafana', 'gateway', 'orders', 'products', 'users', 'otel-collector', 'prometheus', 'loki', 'tempo')]
    [string[]]$Name = @()
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_local-common.ps1')

$allProcessNames = @('web', 'grafana', 'gateway', 'orders', 'products', 'users', 'otel-collector', 'prometheus', 'loki', 'tempo')
$processNames = @(if ($Name.Count -gt 0) { $Name } else { $allProcessNames })

foreach ($processName in $processNames) {
    $running = Get-RunningLocalProcess $processName
    if ($null -ne $running) {
        Write-LocalStep "Stopping $processName (PID $($running.Id))"
        Stop-LocalProcessByName $processName
    } else {
        $pidFile = Join-Path $PidsRoot "$processName.pid"
        if (Test-Path -LiteralPath $pidFile) {
            Remove-Item -LiteralPath $pidFile -Force -ErrorAction SilentlyContinue
        }
    }
}

if ($PurgeData) {
    if ($Name.Count -gt 0) {
        throw '-PurgeData cannot be combined with -Name. Stop all processes to purge shared telemetry data.'
    }
    Start-Sleep -Milliseconds 500
    Write-LocalStep 'Purging local telemetry and runtime data'
    foreach ($directory in $DataRoot, $LogsRoot) {
        if (Test-Path -LiteralPath $directory) {
            Remove-Item -LiteralPath $directory -Recurse -Force
        }
    }
    $directories = @(
        $DataRoot, $LogsRoot,
        (Join-Path $DataRoot 'tempo\wal'), (Join-Path $DataRoot 'tempo\traces'), (Join-Path $DataRoot 'loki'),
        (Join-Path $DataRoot 'prometheus'), (Join-Path $DataRoot 'grafana\plugins'), (Join-Path $LogsRoot 'grafana')
    )
    foreach ($directory in $directories) {
        New-Item -ItemType Directory -Force -Path $directory | Out-Null
    }
}

Write-Host ''
Write-Host 'Local processes stopped.' -ForegroundColor Green
