Set-StrictMode -Version Latest

$RepoRoot = Split-Path -Parent $PSScriptRoot
$LocalRoot = Join-Path $RepoRoot '.local'
$ToolsRoot = Join-Path $LocalRoot 'tools'
$DownloadsRoot = Join-Path $LocalRoot 'downloads'
$ConfigRoot = Join-Path $LocalRoot 'config'
$DataRoot = Join-Path $LocalRoot 'data'
$LogsRoot = Join-Path $LocalRoot 'logs'
$PidsRoot = Join-Path $LocalRoot 'pids'
$WebRoot = Join-Path $RepoRoot 'src\Web'
$K6Script = Join-Path $RepoRoot 'tests\k6\checkout.js'

function Write-LocalStep {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Write-LocalWarn {
    param([Parameter(Mandatory)][string]$Message)
    Write-Host "WARN: $Message" -ForegroundColor Yellow
}

function Get-ForwardSlashPath {
    param([Parameter(Mandatory)][string]$Path)
    return ($Path -replace '\\', '/')
}

function Get-LocalToolPath {
    param([Parameter(Mandatory)][string]$ExeName)
    $tool = Get-ChildItem -LiteralPath $ToolsRoot -Recurse -File -Filter $ExeName -ErrorAction SilentlyContinue |
        Sort-Object FullName | Select-Object -First 1
    if ($null -eq $tool) {
        throw "Tool '$ExeName' was not found under '$ToolsRoot'. Run scripts/setup-local.ps1 first."
    }
    return $tool.FullName
}

function Get-GrafanaHomePath {
    $exe = Get-LocalToolPath 'grafana.exe'
    $bin = Split-Path -Parent $exe
    return Split-Path -Parent $bin
}

function ConvertTo-ArgumentString {
    param([string[]]$Arguments)
    $quoted = foreach ($argument in $Arguments) {
        if ($null -eq $argument) { continue }
        if ($argument -match '[\s"]') {
            '"' + ($argument -replace '"', '\"') + '"'
        } else {
            $argument
        }
    }
    return ($quoted -join ' ')
}

function Start-LocalProcess {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$ArgumentList = @(),
        [Parameter(Mandatory)][string]$WorkingDirectory,
        [hashtable]$Environment = @{}
    )

    New-Item -ItemType Directory -Force -Path $LogsRoot, $PidsRoot | Out-Null
    $stdout = Join-Path $LogsRoot "$Name.out.log"
    $stderr = Join-Path $LogsRoot "$Name.err.log"

    $saved = @{}
    foreach ($key in $Environment.Keys) {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key, [string]$Environment[$key])
    }

    try {
        $process = Start-Process -FilePath $FilePath `
            -ArgumentList (ConvertTo-ArgumentString $ArgumentList) `
            -WorkingDirectory $WorkingDirectory `
            -RedirectStandardOutput $stdout `
            -RedirectStandardError $stderr `
            -WindowStyle Hidden `
            -PassThru
    } finally {
        foreach ($key in $saved.Keys) {
            [Environment]::SetEnvironmentVariable($key, $saved[$key])
        }
    }

    Set-Content -LiteralPath (Join-Path $PidsRoot "$Name.pid") -Value $process.Id -Encoding ascii
    Set-Content -LiteralPath (Join-Path $PidsRoot "$Name.name") -Value $process.ProcessName -Encoding ascii
    return $process
}

function Get-LocalPid {
    param([Parameter(Mandatory)][string]$Name)
    $pidFile = Join-Path $PidsRoot "$Name.pid"
    if (-not (Test-Path -LiteralPath $pidFile)) {
        return $null
    }
    $value = (Get-Content -LiteralPath $pidFile -ErrorAction SilentlyContinue | Select-Object -First 1)
    if ($null -eq $value) {
        return $null
    }
    $parsed = 0
    if ([int]::TryParse($value.Trim(), [ref]$parsed)) {
        return $parsed
    }
    return $null
}

function Get-LocalProcessName {
    param([Parameter(Mandatory)][string]$Name)
    $nameFile = Join-Path $PidsRoot "$Name.name"
    if (-not (Test-Path -LiteralPath $nameFile)) {
        return $null
    }
    $value = (Get-Content -LiteralPath $nameFile -ErrorAction SilentlyContinue | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($value)) {
        return $null
    }
    return $value.Trim()
}

function Get-RunningLocalProcess {
    param([Parameter(Mandatory)][string]$Name)
    $processId = Get-LocalPid $Name
    if ($null -eq $processId) {
        return $null
    }
    $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        return $null
    }
    $expectedName = Get-LocalProcessName $Name
    if ($null -ne $expectedName -and $process.ProcessName -ne $expectedName) {
        return $null
    }
    return $process
}

function Test-PortInUse {
    param([Parameter(Mandatory)][int]$Port)
    $listener = Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue | Select-Object -First 1
    return ($null -ne $listener)
}

function Show-ProcessLogTail {
    param([Parameter(Mandatory)][string]$Name, [int]$Lines = 30)
    foreach ($suffix in 'out', 'err') {
        $file = Join-Path $LogsRoot "$Name.$suffix.log"
        if (Test-Path -LiteralPath $file) {
            Write-Host "--- $file (last $Lines lines) ---" -ForegroundColor DarkGray
            Get-Content -LiteralPath $file -Tail $Lines -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_ }
        }
    }
}

function Wait-LocalHttp {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Url,
        [int]$TimeoutSeconds = 90,
        [int]$ProcessId = 0
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if ($ProcessId -gt 0 -and -not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) {
            Show-ProcessLogTail $Name
            throw "Process '$Name' exited before becoming ready at $Url."
        }
        try {
            $response = Invoke-WebRequest -Uri $Url -TimeoutSec 3 -SkipHttpErrorCheck -ErrorAction Stop
            if ($response.StatusCode -ge 200 -and $response.StatusCode -lt 400) {
                return
            }
        } catch {
        }
        Start-Sleep -Milliseconds 500
    }

    Show-ProcessLogTail $Name
    throw "Timed out after ${TimeoutSeconds}s waiting for '$Name' at $Url."
}

function Wait-LocalTcp {
    param(
        [Parameter(Mandatory)][string]$HostName,
        [Parameter(Mandatory)][int]$Port,
        [int]$TimeoutSeconds = 5
    )
    $client = [System.Net.Sockets.TcpClient]::new()
    try {
        $task = $client.ConnectAsync($HostName, $Port)
        return ($task.Wait($TimeoutSeconds * 1000) -and $client.Connected)
    } catch {
        return $false
    } finally {
        $client.Dispose()
    }
}

function Stop-LocalProcessByName {
    param([Parameter(Mandatory)][string]$Name)
    $processId = Get-LocalPid $Name
    $pidFile = Join-Path $PidsRoot "$Name.pid"
    $nameFile = Join-Path $PidsRoot "$Name.name"
    if ($null -ne $processId) {
        $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
        if ($null -ne $process) {
            $expectedName = Get-LocalProcessName $Name
            if ($null -eq $expectedName -or $process.ProcessName -eq $expectedName) {
                & taskkill.exe /PID $processId /T /F *> $null
            }
        }
    }
    if (Test-Path -LiteralPath $pidFile) {
        Remove-Item -LiteralPath $pidFile -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $nameFile) {
        Remove-Item -LiteralPath $nameFile -Force -ErrorAction SilentlyContinue
    }
}
