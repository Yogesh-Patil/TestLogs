#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_local-common.ps1')

$components = @(
    [pscustomobject]@{ Name = 'tempo'; HealthUrl = 'http://127.0.0.1:3200/ready'; Url = 'http://localhost:3200' },
    [pscustomobject]@{ Name = 'loki'; HealthUrl = 'http://127.0.0.1:3100/ready'; Url = 'http://localhost:3100' },
    [pscustomobject]@{ Name = 'prometheus'; HealthUrl = 'http://127.0.0.1:9090/-/ready'; Url = 'http://localhost:9090' },
    [pscustomobject]@{ Name = 'otel-collector'; HealthUrl = 'http://127.0.0.1:13133/'; Url = 'localhost:4317/4318' },
    [pscustomobject]@{ Name = 'users'; HealthUrl = 'http://127.0.0.1:5101/health/ready'; Url = 'http://localhost:5101' },
    [pscustomobject]@{ Name = 'products'; HealthUrl = 'http://127.0.0.1:5102/health/ready'; Url = 'http://localhost:5102' },
    [pscustomobject]@{ Name = 'orders'; HealthUrl = 'http://127.0.0.1:5103/health/ready'; Url = 'http://localhost:5103' },
    [pscustomobject]@{ Name = 'gateway'; HealthUrl = 'http://127.0.0.1:5000/health/ready'; Url = 'http://localhost:5000' },
    [pscustomobject]@{ Name = 'grafana'; HealthUrl = 'http://127.0.0.1:3000/api/health'; Url = 'http://localhost:3000' },
    [pscustomobject]@{ Name = 'web'; HealthUrl = 'http://127.0.0.1:8081/'; Url = 'http://localhost:8081' }
)

$rows = foreach ($component in $components) {
    $process = Get-RunningLocalProcess $component.Name
    $healthy = $false
    try {
        $response = Invoke-WebRequest -Uri $component.HealthUrl -TimeoutSec 3 -SkipHttpErrorCheck -ErrorAction Stop
        $healthy = ($response.StatusCode -ge 200 -and $response.StatusCode -lt 400)
    } catch {
        $healthy = $false
    }
    [pscustomobject]@{
        Component = $component.Name
        Process = if ($process) { "running (PID $($process.Id))" } else { 'not running' }
        Health = if ($healthy) { 'ok' } else { 'unavailable' }
        Url = $component.Url
    }
}

$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
Write-Host ("SQL Server localhost:1433: " + $(if (Wait-LocalTcp -HostName '127.0.0.1' -Port 1433 -TimeoutSeconds 2) { 'reachable' } else { 'unreachable' }))

if ($rows | Where-Object { $_.Health -ne 'ok' }) {
    Write-Host ''
    Write-Host "Logs are in $LogsRoot" -ForegroundColor Yellow
}
