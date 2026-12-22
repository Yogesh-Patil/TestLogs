#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$GrafanaUrl = 'http://127.0.0.1:3000',
    [string]$AdminUser = 'admin',
    [string]$AdminPassword = '',
    [switch]$Watch,
    [int]$Seconds = 180,
    [int]$IntervalSeconds = 10
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_local-common.ps1')

if ([string]::IsNullOrWhiteSpace($AdminPassword)) {
    $AdminPassword = if ($env:GRAFANA_ADMIN_PASSWORD) { $env:GRAFANA_ADMIN_PASSWORD } else { 'admin' }
}

$basic = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("${AdminUser}:${AdminPassword}"))
$headers = @{ Authorization = "Basic $basic" }

function Get-GrafanaAlerts {
    $response = Invoke-RestMethod -Uri "$GrafanaUrl/api/prometheus/grafana/api/v1/rules" -Headers $headers -TimeoutSec 10
    $rows = [System.Collections.Generic.List[object]]::new()
    foreach ($group in $response.data.groups) {
        foreach ($rule in $group.rules) {
            $state = if ($rule.state) { [string]$rule.state } else { 'inactive' }
            $isActive = $state -in @('firing', 'pending', 'alerting')
            $alertLabels = @()
            if ($isActive -and $null -ne $rule.alerts) {
                foreach ($alert in $rule.alerts) {
                    if ($alert.state -notin @('Alerting', 'Pending')) {
                        continue
                    }
                    $serviceName = $null
                    if ($null -ne $alert.labels) {
                        $property = $alert.labels.PSObject.Properties['service_name']
                        if ($null -ne $property) {
                            $serviceName = [string]$property.Value
                        }
                    }
                    if ($serviceName) {
                        $alertLabels += "service_name=$serviceName"
                    } else {
                        $alertLabels += ([string]$alert.state).ToLowerInvariant()
                    }
                }
            }
            $rows.Add([pscustomobject]@{
                Group = $group.name
                Name = $rule.name
                State = $state
                Health = if ($rule.health) { $rule.health } else { 'unknown' }
                Labels = ($alertLabels -join '; ')
            })
        }
    }
    return $rows
}

function Show-AlertSnapshot {
    $rows = Get-GrafanaAlerts
    $active = @($rows | Where-Object { $_.State -in @('firing', 'pending', 'alerting') })
    Write-Host ("[{0}] {1} rule(s), {2} firing/pending" -f (Get-Date -Format 'HH:mm:ss'), $rows.Count, $active.Count)
    $rows | Sort-Object Group, Name | Format-Table -AutoSize Group, State, Health, Name, Labels | Out-String -Width 240 | Write-Host
    if ($active.Count -eq 0) {
        Write-Host 'No active alerts.' -ForegroundColor Green
    } else {
        Write-Host ("Active: " + (($active | ForEach-Object { "$($_.Name) [$($_.State)] $(if ($_.Labels) { $_.Labels })" }) -join ' | ')) -ForegroundColor Yellow
    }
    return $rows
}

try {
    if (-not $Watch) {
        $null = Show-AlertSnapshot
        exit 0
    }

    $deadline = (Get-Date).AddSeconds($Seconds)
    while ($true) {
        Write-Host ''
        $null = Show-AlertSnapshot
        if ((Get-Date) -ge $deadline) {
            break
        }
        Start-Sleep -Seconds $IntervalSeconds
    }
} catch {
    throw "Could not query Grafana alert rules at $GrafanaUrl. Is the stack running? $($_.Exception.Message)"
}
