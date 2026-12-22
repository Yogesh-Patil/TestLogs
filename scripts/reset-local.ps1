#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$KeepTelemetry,
    [switch]$KeepDatabases
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_local-common.ps1')

if ($KeepTelemetry) {
    & (Join-Path $PSScriptRoot 'stop-local.ps1')
} else {
    & (Join-Path $PSScriptRoot 'stop-local.ps1') -PurgeData
}

if (-not $KeepDatabases) {
    $sqlcmd = Get-Command sqlcmd -ErrorAction SilentlyContinue
    if ($null -eq $sqlcmd) {
        Write-LocalWarn 'sqlcmd was not found; databases were not reset. Drop CommerceUsers, CommerceProducts and CommerceOrders manually if needed.'
    } else {
        Write-LocalStep 'Dropping Commerce databases (fresh migrations and seed on next start)'
        $query = @"
IF DB_ID('CommerceUsers') IS NOT NULL BEGIN ALTER DATABASE [CommerceUsers] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [CommerceUsers]; END;
IF DB_ID('CommerceProducts') IS NOT NULL BEGIN ALTER DATABASE [CommerceProducts] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [CommerceProducts]; END;
IF DB_ID('CommerceOrders') IS NOT NULL BEGIN ALTER DATABASE [CommerceOrders] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [CommerceOrders]; END;
"@
        & sqlcmd -S localhost,1433 -E -C -Q $query -b *> $null
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to drop Commerce databases with sqlcmd (exit code $LASTEXITCODE)."
        }
    }
}

Write-Host ''
Write-Host 'Local environment reset complete. Run .\scripts\start-local.ps1 to recreate data.' -ForegroundColor Green
