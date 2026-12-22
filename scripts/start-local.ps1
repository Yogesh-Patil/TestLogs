#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$SkipBuild,
    [switch]$NoWeb
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_local-common.ps1')

function Ensure-Started {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$ArgumentList = @(),
        [Parameter(Mandatory)][string]$WorkingDirectory,
        [hashtable]$Environment = @{},
        [int[]]$Ports = @(),
        [Parameter(Mandatory)][string]$HealthUrl,
        [int]$TimeoutSeconds = 90
    )

    $running = Get-RunningLocalProcess $Name
    if ($null -ne $running) {
        Write-LocalStep "$Name already running (PID $($running.Id))"
        return $running
    }

    foreach ($port in $Ports) {
        if (Test-PortInUse $port) {
            throw "Port $port required by '$Name' is already in use. Stop the conflicting process or run scripts/stop-local.ps1."
        }
    }

    Write-LocalStep "Starting $Name"
    $process = Start-LocalProcess -Name $Name -FilePath $FilePath -ArgumentList $ArgumentList `
        -WorkingDirectory $WorkingDirectory -Environment $Environment
    Wait-LocalHttp -Name $Name -Url $HealthUrl -TimeoutSeconds $TimeoutSeconds -ProcessId $process.Id
    Write-Host "    $Name ready (PID $($process.Id))" -ForegroundColor Green
    return $process
}

$requiredConfigs = @(
    'otel-collector.yaml', 'prometheus.yml', 'tempo.yaml', 'loki.yaml',
    'grafana\provisioning\datasources\datasources.yaml',
    'grafana\provisioning\dashboards\dashboards.yaml',
    'grafana\provisioning\alerting\alert-rules.yaml'
)
foreach ($config in $requiredConfigs) {
    if (-not (Test-Path -LiteralPath (Join-Path $ConfigRoot $config))) {
        throw "Local configuration '$config' is missing. Run scripts/setup-local.ps1 first."
    }
}

$tempoExe = Get-LocalToolPath 'tempo.exe'
$lokiExe = Get-LocalToolPath 'loki-windows-amd64.exe'
$prometheusExe = Get-LocalToolPath 'prometheus.exe'
$otelExe = Get-LocalToolPath 'otelcol-contrib.exe'
$grafanaExe = Get-LocalToolPath 'grafana.exe'
$grafanaHome = Get-GrafanaHomePath
$k6Exe = Get-LocalToolPath 'k6.exe'
$nodeExe = (Get-Command node -ErrorAction Stop).Source

$appProcessNames = @('users', 'products', 'orders', 'gateway')
$runningApps = @($appProcessNames | Where-Object { $null -ne (Get-RunningLocalProcess $_) })
if (-not $SkipBuild) {
    if ($runningApps.Count -eq 0) {
        Write-LocalStep 'Building .NET solution'
        Push-Location $RepoRoot
        try {
            & dotnet build CommerceObservability.slnx --nologo -v:minimal
            if ($LASTEXITCODE -ne 0) {
                throw "dotnet build failed with exit code $LASTEXITCODE."
            }
        } finally {
            Pop-Location
        }
    } else {
        Write-LocalStep "Skipping build because application processes are already running: $($runningApps -join ', ')"
    }
}

$tempoConfig = Join-Path $ConfigRoot 'tempo.yaml'
$lokiConfig = Join-Path $ConfigRoot 'loki.yaml'
$prometheusConfig = Join-Path $ConfigRoot 'prometheus.yml'
$otelConfig = Join-Path $ConfigRoot 'otel-collector.yaml'

Ensure-Started -Name 'tempo' -FilePath $tempoExe `
    -ArgumentList @("-config.file=$tempoConfig") `
    -WorkingDirectory (Join-Path $DataRoot 'tempo') `
    -Ports @(3200, 9095, 14317, 14318) `
    -HealthUrl 'http://127.0.0.1:3200/ready' | Out-Null

Ensure-Started -Name 'loki' -FilePath $lokiExe `
    -ArgumentList @("-config.file=$lokiConfig") `
    -WorkingDirectory (Join-Path $DataRoot 'loki') `
    -Ports @(3100, 9096) `
    -HealthUrl 'http://127.0.0.1:3100/ready' | Out-Null

Ensure-Started -Name 'prometheus' -FilePath $prometheusExe `
    -ArgumentList @(
        "--config.file=$prometheusConfig",
        "--storage.tsdb.path=$(Join-Path $DataRoot 'prometheus')",
        '--storage.tsdb.retention.time=2d',
        '--web.enable-lifecycle',
        '--web.enable-remote-write-receiver'
    ) `
    -WorkingDirectory (Join-Path $DataRoot 'prometheus') `
    -Ports @(9090) `
    -HealthUrl 'http://127.0.0.1:9090/-/ready' | Out-Null

Ensure-Started -Name 'otel-collector' -FilePath $otelExe `
    -ArgumentList @("--config=$otelConfig") `
    -WorkingDirectory $RepoRoot `
    -Ports @(4317, 4318, 8888, 13133) `
    -HealthUrl 'http://127.0.0.1:13133/' | Out-Null

$observabilityEnv = @{
    Observability__Enabled = 'true'
    Observability__OtlpEndpoint = 'http://localhost:4317'
    Observability__Environment = 'local-windows'
    OTEL_METRIC_EXPORT_INTERVAL = '15000'
}

$usersEnv = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    ASPNETCORE_URLS = 'http://localhost:5101'
    Urls = 'http://localhost:5101'
    Seed__Enabled = 'true'
    Demo__Enabled = 'true'
} + $observabilityEnv

$productsEnv = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    ASPNETCORE_URLS = 'http://localhost:5102'
    Urls = 'http://localhost:5102'
    Seed__Enabled = 'true'
    Demo__Enabled = 'true'
} + $observabilityEnv

$ordersEnv = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    ASPNETCORE_URLS = 'http://localhost:5103'
    Urls = 'http://localhost:5103'
    Seed__Enabled = 'true'
    Demo__Enabled = 'true'
    Services__Users__BaseUrl = 'http://localhost:5101'
    Services__Products__BaseUrl = 'http://localhost:5102'
} + $observabilityEnv

$gatewayEnv = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    ASPNETCORE_URLS = 'http://localhost:5000'
    Urls = 'http://localhost:5000'
    Demo__Enabled = 'true'
} + $observabilityEnv

$usersProject = Join-Path $RepoRoot 'src\Services\Users\Commerce.Users.Api'
$productsProject = Join-Path $RepoRoot 'src\Services\Products\Commerce.Products.Api'
$ordersProject = Join-Path $RepoRoot 'src\Services\Orders\Commerce.Orders.Api'
$gatewayProject = Join-Path $RepoRoot 'src\Gateway\Commerce.Gateway'

Ensure-Started -Name 'users' `
    -FilePath (Join-Path $usersProject 'bin\Debug\net11.0\Commerce.Users.Api.exe') `
    -WorkingDirectory $usersProject -Environment $usersEnv -Ports @(5101) `
    -HealthUrl 'http://127.0.0.1:5101/health/ready' -TimeoutSeconds 120 | Out-Null

Ensure-Started -Name 'products' `
    -FilePath (Join-Path $productsProject 'bin\Debug\net11.0\Commerce.Products.Api.exe') `
    -WorkingDirectory $productsProject -Environment $productsEnv -Ports @(5102) `
    -HealthUrl 'http://127.0.0.1:5102/health/ready' -TimeoutSeconds 120 | Out-Null

Ensure-Started -Name 'orders' `
    -FilePath (Join-Path $ordersProject 'bin\Debug\net11.0\Commerce.Orders.Api.exe') `
    -WorkingDirectory $ordersProject -Environment $ordersEnv -Ports @(5103) `
    -HealthUrl 'http://127.0.0.1:5103/health/ready' -TimeoutSeconds 120 | Out-Null

Ensure-Started -Name 'gateway' `
    -FilePath (Join-Path $gatewayProject 'bin\Debug\net11.0\Commerce.Gateway.exe') `
    -WorkingDirectory $gatewayProject -Environment $gatewayEnv -Ports @(5000) `
    -HealthUrl 'http://127.0.0.1:5000/health/ready' -TimeoutSeconds 120 | Out-Null

$grafanaPassword = if ($env:GRAFANA_ADMIN_PASSWORD) { $env:GRAFANA_ADMIN_PASSWORD } else { 'admin' }
$grafanaEnv = @{
    GF_PATHS_DATA = Join-Path $DataRoot 'grafana'
    GF_PATHS_LOGS = Join-Path $LogsRoot 'grafana'
    GF_PATHS_PLUGINS = Join-Path $DataRoot 'grafana\plugins'
    GF_PATHS_PROVISIONING = Join-Path $ConfigRoot 'grafana\provisioning'
    GF_DASHBOARDS_DEFAULT_HOME_DASHBOARD_PATH = Join-Path $RepoRoot 'infra\grafana\dashboards\commerce-overview.json'
    GF_SERVER_HTTP_ADDR = '127.0.0.1'
    GF_SERVER_HTTP_PORT = '3000'
    GF_SECURITY_ADMIN_USER = 'admin'
    GF_SECURITY_ADMIN_PASSWORD = $grafanaPassword
    GF_USERS_ALLOW_SIGN_UP = 'false'
    GF_AUTH_ANONYMOUS_ENABLED = 'true'
    GF_AUTH_ANONYMOUS_ORG_ROLE = 'Viewer'
    GF_ANALYTICS_REPORTING_ENABLED = 'false'
    GF_ANALYTICS_CHECK_FOR_UPDATES = 'false'
    GF_ANALYTICS_CHECK_FOR_PLUGIN_UPDATES = 'false'
}

Ensure-Started -Name 'grafana' -FilePath $grafanaExe `
    -ArgumentList @('server', "--homepath=$grafanaHome") `
    -WorkingDirectory $grafanaHome -Environment $grafanaEnv -Ports @(3000) `
    -HealthUrl 'http://127.0.0.1:3000/api/health' -TimeoutSeconds 120 | Out-Null

if (-not $NoWeb) {
    $viteBin = Join-Path $WebRoot 'node_modules\vite\bin\vite.js'
    if (-not (Test-Path -LiteralPath $viteBin)) {
        throw "Vite is not installed at '$viteBin'. Run scripts/setup-local.ps1 first."
    }
    Ensure-Started -Name 'web' -FilePath $nodeExe `
        -ArgumentList @($viteBin, '--strictPort') `
        -WorkingDirectory $WebRoot -Ports @(8081) `
        -HealthUrl 'http://127.0.0.1:8081/' -TimeoutSeconds 90 | Out-Null
}

Write-Host ''
Write-Host 'Commerce Observability is running locally on Windows.' -ForegroundColor Green
Write-Host ''
Write-Host '  Storefront:     http://localhost:8081'
Write-Host '  Gateway:        http://localhost:5000'
Write-Host "  Grafana:        http://localhost:3000 (admin / $grafanaPassword, anonymous Viewer enabled)"
Write-Host '  Prometheus:     http://localhost:9090'
Write-Host '  Tempo:          http://localhost:3200'
Write-Host '  Loki:           http://localhost:3100'
Write-Host '  OTel Collector: localhost:4317 (gRPC) / localhost:4318 (HTTP)'
Write-Host '  SQL Server:     localhost:1433 (Windows authentication)'
Write-Host ''
Write-Host "Logs: $LogsRoot"
Write-Host "k6:   $k6Exe"
Write-Host ''
Write-Host 'Run a scenario:   .\scripts\run-scenario.ps1 -Scenario clean -Duration 3m'
Write-Host 'Check alerts:     .\scripts\check-alerts.ps1 -Watch -Seconds 180'
Write-Host 'Stop everything:  .\scripts\stop-local.ps1'
