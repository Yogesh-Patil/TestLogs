#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('clean', 'slow-order', 'slow-product', 'product-error', 'order-error')]
    [string]$Scenario = 'clean',
    [string]$Duration = '3m',
    [int]$Rate = 5,
    [string]$BaseUrl = 'http://localhost:8081',
    [string]$TestId = ''
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_local-common.ps1')

if (-not (Test-Path -LiteralPath $K6Script)) {
    throw "k6 script not found at '$K6Script'."
}
if (-not (Wait-LocalTcp -HostName '127.0.0.1' -Port 8081 -TimeoutSeconds 2) -and $BaseUrl -match 'localhost:8081|127\.0\.0\.1:8081') {
    throw 'The storefront is not listening on http://localhost:8081. Run scripts/start-local.ps1 first.'
}

$k6Exe = Get-LocalToolPath 'k6.exe'
New-Item -ItemType Directory -Force -Path $LogsRoot | Out-Null

if ([string]::IsNullOrWhiteSpace($TestId)) {
    $TestId = "$Scenario-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
}
$summaryPath = Join-Path $LogsRoot "k6-$TestId.json"

$expectations = @{
    'clean' = 'Expect HTTP 201 and no tuned alerts firing.'
    'slow-order' = 'Expect server P95 alert (commerce-api-p95-high) to fire for gateway/orders; commerce-order-duration-p95 stays normal (blind spot).'
    'slow-product' = 'Expect commerce-api-p95-high and commerce-order-duration-p95 to fire.'
    'product-error' = 'Expect commerce-api-5xx-ratio and commerce-dependency-failures to fire; noisy rule fires too.'
    'order-error' = 'Expect commerce-api-5xx-ratio and commerce-noisy-any-5xx to fire; commerce-dependency-failures stays normal.'
}

Write-LocalStep "Running k6 scenario '$Scenario' for $Duration at $Rate iterations/s against $BaseUrl"
Write-Host "    $($expectations[$Scenario])"
Write-Host "    TestId: $TestId"
Write-Host "    Summary export: $summaryPath"
Write-Host ''

$k6Args = @(
    'run',
    '--no-color',
    '--summary-export', $summaryPath,
    '--env', "BASE_URL=$BaseUrl",
    '--env', "SCENARIO=$Scenario",
    '--env', "DURATION=$Duration",
    '--env', "RATE=$Rate",
    '--env', "TEST_ID=$TestId",
    $K6Script
)

& $k6Exe @k6Args
$exitCode = $LASTEXITCODE

Write-Host ''
if ($exitCode -eq 0) {
    Write-LocalStep "k6 scenario '$Scenario' completed successfully"
} else {
    Write-LocalWarn "k6 scenario '$Scenario' exited with code $exitCode"
}
Write-Host 'Evaluate alerts: .\scripts\check-alerts.ps1 -Watch -Seconds 180'
Write-Host 'Grafana:         http://localhost:3000/d/commerce-overview'
Write-Host 'Drilldown:       http://localhost:3000/d/commerce-drilldown'

exit $exitCode
