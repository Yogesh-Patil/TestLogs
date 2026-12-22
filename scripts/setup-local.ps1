#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$SkipDownload,
    [switch]$SkipSqlCheck
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

. (Join-Path $PSScriptRoot '_local-common.ps1')

function Assert-Command {
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Hint)
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) {
        throw "'$Name' is required. $Hint"
    }
}

function Get-ToolSpecs {
    return @(
        [pscustomobject]@{
            Name = 'otel-collector'
            Exe = 'otelcol-contrib.exe'
            Url = 'https://github.com/open-telemetry/opentelemetry-collector-releases/releases/download/v0.167.0/otelcol-contrib_0.167.0_windows_amd64.tar.gz'
            Archive = 'otelcol-contrib_0.167.0_windows_amd64.tar.gz'
        },
        [pscustomobject]@{
            Name = 'prometheus'
            Exe = 'prometheus.exe'
            Url = 'https://github.com/prometheus/prometheus/releases/download/v3.17.0/prometheus-3.17.0.windows-amd64.zip'
            Archive = 'prometheus-3.17.0.windows-amd64.zip'
        },
        [pscustomobject]@{
            Name = 'tempo'
            Exe = 'tempo.exe'
            Url = 'https://github.com/grafana/tempo/releases/download/v2.10.11/tempo_2.10.11_windows_amd64.tar.gz'
            Archive = 'tempo_2.10.11_windows_amd64.tar.gz'
        },
        [pscustomobject]@{
            Name = 'loki'
            Exe = 'loki-windows-amd64.exe'
            Url = 'https://github.com/grafana/loki/releases/download/v3.7.11/loki-windows-amd64.exe.zip'
            Archive = 'loki-windows-amd64.exe.zip'
        },
        [pscustomobject]@{
            Name = 'grafana'
            Exe = 'grafana.exe'
            Url = 'https://dl.grafana.com/oss/release/grafana-12.4.17.windows-amd64.zip'
            Archive = 'grafana-12.4.17.windows-amd64.zip'
        },
        [pscustomobject]@{
            Name = 'k6'
            Exe = 'k6.exe'
            Url = 'https://github.com/grafana/k6/releases/download/v1.8.3/k6-v1.8.3-windows-amd64.zip'
            Archive = 'k6-v1.8.3-windows-amd64.zip'
        }
    )
}

function Expand-ToolArchive {
    param([Parameter(Mandatory)][string]$Archive, [Parameter(Mandatory)][string]$Destination)
    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null

    if ($Archive.EndsWith('.zip', [StringComparison]::OrdinalIgnoreCase)) {
        & tar.exe -xf $Archive -C $Destination
    } else {
        & tar.exe -xzf $Archive -C $Destination
    }
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to extract '$Archive' to '$Destination' (tar exit code $LASTEXITCODE)."
    }
}

function Render-LocalConfigs {
    New-Item -ItemType Directory -Force -Path $ConfigRoot | Out-Null
    $tokens = @{
        '__TEMPO_DATA_DIR__' = Get-ForwardSlashPath (Join-Path $DataRoot 'tempo')
        '__LOKI_DATA_DIR__' = Get-ForwardSlashPath (Join-Path $DataRoot 'loki')
        '__DASHBOARDS_DIR__' = Get-ForwardSlashPath (Join-Path $RepoRoot 'infra\grafana\dashboards')
    }

    $files = @(
        @{ Source = 'infra\otel\otel-collector.yaml'; Destination = 'otel-collector.yaml' },
        @{ Source = 'infra\prometheus\prometheus.yml'; Destination = 'prometheus.yml' },
        @{ Source = 'infra\tempo\tempo.yaml'; Destination = 'tempo.yaml' },
        @{ Source = 'infra\loki\loki.yaml'; Destination = 'loki.yaml' },
        @{ Source = 'infra\grafana\provisioning\datasources\datasources.yaml'; Destination = 'grafana\provisioning\datasources\datasources.yaml' },
        @{ Source = 'infra\grafana\provisioning\dashboards\dashboards.yaml'; Destination = 'grafana\provisioning\dashboards\dashboards.yaml' },
        @{ Source = 'infra\grafana\provisioning\alerting\alert-rules.yaml'; Destination = 'grafana\provisioning\alerting\alert-rules.yaml' }
    )

    foreach ($file in $files) {
        $sourcePath = Join-Path $RepoRoot $file.Source
        if (-not (Test-Path -LiteralPath $sourcePath)) {
            throw "Config source not found: $sourcePath"
        }
        $content = Get-Content -LiteralPath $sourcePath -Raw
        foreach ($token in $tokens.Keys) {
            $content = $content.Replace($token, $tokens[$token])
        }
        $destinationPath = Join-Path $ConfigRoot $file.Destination
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destinationPath) | Out-Null
        Set-Content -LiteralPath $destinationPath -Value $content -Encoding utf8NoBOM
    }
}

Write-LocalStep 'Checking prerequisites'
Assert-Command 'dotnet' 'Install the .NET 11 SDK.'
Assert-Command 'node' 'Install Node.js 22 or newer.'
Assert-Command 'npm' 'Install npm with Node.js 22 or newer.'
Assert-Command 'tar.exe' 'Windows tar.exe is required to extract tool archives.'
Assert-Command 'curl.exe' 'Windows curl.exe is required to download tools.'

$sdks = & dotnet --list-sdks
if (-not ($sdks | Where-Object { $_ -match '^11\.' })) {
    throw "The .NET 11 SDK is required. Installed SDKs:`n$($sdks -join "`n")"
}

$nodeVersion = (& node --version).Trim().TrimStart('v')
$nodeMajor = [int]($nodeVersion.Split('.')[0])
if ($nodeMajor -lt 22) {
    throw "Node.js 22+ is required; found v$nodeVersion."
}

if (-not $SkipSqlCheck) {
    Write-LocalStep 'Checking local SQL Server at localhost:1433'
    if (-not (Wait-LocalTcp -HostName '127.0.0.1' -Port 1433 -TimeoutSeconds 2)) {
        throw 'SQL Server is not listening on localhost:1433. Start the SQL Server service (MSSQLSERVER) and rerun setup.'
    }
    $sqlcmd = Get-Command sqlcmd -ErrorAction SilentlyContinue
    if ($null -ne $sqlcmd) {
        & sqlcmd -S localhost,1433 -E -C -Q 'SELECT 1' -b -h -1 *> $null
        if ($LASTEXITCODE -ne 0) {
            throw 'SQL Server is reachable on localhost:1433 but Windows authentication failed. Ensure your Windows user can sign in to SQL Server.'
        }
    } else {
        Write-LocalWarn 'sqlcmd was not found; skipping Windows authentication check. Services will verify database access at startup.'
    }
}

$createdRoots = @($ToolsRoot, $DownloadsRoot, $ConfigRoot, $DataRoot, $LogsRoot, $PidsRoot,
    (Join-Path $DataRoot 'tempo\wal'), (Join-Path $DataRoot 'tempo\traces'), (Join-Path $DataRoot 'loki'),
    (Join-Path $DataRoot 'prometheus'), (Join-Path $DataRoot 'grafana\plugins'), (Join-Path $LogsRoot 'grafana'))
foreach ($directory in $createdRoots) {
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
}

if (-not $SkipDownload) {
    foreach ($tool in Get-ToolSpecs) {
        $existing = Get-ChildItem -LiteralPath $ToolsRoot -Recurse -File -Filter $tool.Exe -ErrorAction SilentlyContinue |
            Sort-Object FullName | Select-Object -First 1
        if ($null -ne $existing) {
            Write-LocalStep "$($tool.Name) already installed at $($existing.FullName)"
            continue
        }

        $archivePath = Join-Path $DownloadsRoot $tool.Archive
        if (-not (Test-Path -LiteralPath $archivePath)) {
            Write-LocalStep "Downloading $($tool.Name) ($($tool.Archive))"
            & curl.exe --fail --location --retry 3 --retry-delay 2 --silent --show-error --output $archivePath $tool.Url
            if ($LASTEXITCODE -ne 0) {
                Remove-Item -LiteralPath $archivePath -Force -ErrorAction SilentlyContinue
                throw "Download failed for $($tool.Name): $($tool.Url)"
            }
        }

        $destination = Join-Path $ToolsRoot $tool.Name
        Write-LocalStep "Extracting $($tool.Name)"
        Expand-ToolArchive -Archive $archivePath -Destination $destination

        $extracted = Get-ChildItem -LiteralPath $destination -Recurse -File -Filter $tool.Exe -ErrorAction SilentlyContinue |
            Sort-Object FullName | Select-Object -First 1
        if ($null -eq $extracted) {
            Remove-Item -LiteralPath $destination -Recurse -Force -ErrorAction SilentlyContinue
            throw "Archive '$($tool.Archive)' did not contain '$($tool.Exe)'."
        }
    }
}

Write-LocalStep 'Rendering local configuration files'
Render-LocalConfigs

if (-not (Test-Path -LiteralPath (Join-Path $WebRoot 'node_modules'))) {
    Write-LocalStep 'Installing frontend dependencies (npm install)'
    Push-Location $WebRoot
    try {
        & npm install --no-fund --no-audit
        if ($LASTEXITCODE -ne 0) {
            throw "npm install failed with exit code $LASTEXITCODE."
        }
    } finally {
        Pop-Location
    }
} else {
    Write-LocalStep 'Frontend dependencies already present'
}

Write-Host ''
Write-Host 'Local Windows setup complete.' -ForegroundColor Green
Write-Host "Tools:    $ToolsRoot"
Write-Host "Configs:  $ConfigRoot"
Write-Host "Data:     $DataRoot"
Write-Host "Logs:     $LogsRoot"
Write-Host ''
Write-Host 'Next: .\scripts\start-local.ps1'
