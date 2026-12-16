[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('start', 'stop', 'status')]
    [string]$Action = 'start',

    [int]$HostPort = 5189,
    [int]$WebPort = 5173,
    [switch]$OpenBrowser
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$RuntimeDir = Join-Path $RepoRoot 'TestResults\demo-runtime'
$PidFile = Join-Path $RuntimeDir 'pids.json'
$HostOutLog = Join-Path $RuntimeDir 'host.out.log'
$HostErrLog = Join-Path $RuntimeDir 'host.err.log'
$WebOutLog = Join-Path $RuntimeDir 'web.out.log'
$WebErrLog = Join-Path $RuntimeDir 'web.err.log'

$HostUrl = "http://127.0.0.1:$HostPort"
$HealthUrl = "$HostUrl/api/health"
$WebUrl = "http://127.0.0.1:$WebPort"

function Test-ProcessAlive([int]$ProcessId) {
    if ($ProcessId -le 0) { return $false }
    try {
        $null = Get-Process -Id $ProcessId -ErrorAction Stop
        return $true
    } catch {
        return $false
    }
}

function Test-HttpReady([string]$Url) {
    try {
        $resp = Invoke-WebRequest -Uri $Url -Method Get -TimeoutSec 2 -UseBasicParsing -ErrorAction Stop
        return ($resp.StatusCode -ge 200 -and $resp.StatusCode -lt 400)
    } catch {
        return $false
    }
}

function Get-ListeningPids([int]$Port) {
    try {
        return @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
            Select-Object -ExpandProperty OwningProcess -Unique)
    } catch {
        return @()
    }
}

function Stop-ProcessTree([int]$ProcessId) {
    if (-not (Test-ProcessAlive $ProcessId)) { return }
    & taskkill.exe /PID $ProcessId /T /F 2>$null | Out-Null
}

function Read-PidState {
    if (-not (Test-Path $PidFile)) { return $null }
    try {
        return Get-Content -Path $PidFile -Raw -Encoding UTF8 | ConvertFrom-Json
    } catch {
        return $null
    }
}

function Show-LogTail([string]$Label, [string]$Path) {
    if (Test-Path $Path) {
        $content = Get-Content -Path $Path -Tail 25 -ErrorAction SilentlyContinue
        if ($content) {
            Write-Host "---- $Label ($Path) ----" -ForegroundColor Yellow
            $content | ForEach-Object { Write-Host $_ }
        }
    }
}

function Stop-Demo {
    $state = Read-PidState
    $targetHostPort = if ($state -and $state.hostPort) { [int]$state.hostPort } else { $HostPort }
    $targetWebPort = if ($state -and $state.webPort) { [int]$state.webPort } else { $WebPort }

    $stoppedAny = $false
    if ($state) {
        foreach ($procId in @($state.webPid, $state.hostPid)) {
            if ($procId -and (Test-ProcessAlive ([int]$procId))) {
                Stop-ProcessTree ([int]$procId)
                $stoppedAny = $true
            }
        }
    }

    # 兜底清理仍在监听演示端口的同类子进程（dotnet / TenonReport.Sample.Host / node）
    foreach ($port in @($targetWebPort, $targetHostPort)) {
        foreach ($procId in (Get-ListeningPids $port)) {
            try {
                $proc = Get-Process -Id $procId -ErrorAction Stop
                if ($proc.ProcessName -in @('TenonReport.Sample.Host', 'dotnet', 'node')) {
                    Stop-ProcessTree $procId
                    $stoppedAny = $true
                }
            } catch {
                # 进程已退出
            }
        }
    }

    if (Test-Path $PidFile) {
        Remove-Item -Path $PidFile -Force -ErrorAction SilentlyContinue
    }

    Start-Sleep -Milliseconds 500
    $leftHost = @(Get-ListeningPids $targetHostPort)
    $leftWeb = @(Get-ListeningPids $targetWebPort)
    if ($leftHost.Count -gt 0 -or $leftWeb.Count -gt 0) {
        Write-Warning "端口仍有非本脚本管理的进程占用（Host $targetHostPort : $($leftHost -join ','); Web $targetWebPort : $($leftWeb -join ',')）。"
        exit 1
    }

    if ($stoppedAny) {
        Write-Host "已停止 TenonReport 示例前后端服务（端口 $targetHostPort / $targetWebPort 已释放）。" -ForegroundColor Green
    } else {
        Write-Host "TenonReport 示例服务当前未运行（端口 $targetHostPort / $targetWebPort 空闲）。" -ForegroundColor Cyan
    }
}

function Show-Status {
    $state = Read-PidState
    $hPort = if ($state -and $state.hostPort) { [int]$state.hostPort } else { $HostPort }
    $wPort = if ($state -and $state.webPort) { [int]$state.webPort } else { $WebPort }
    $hOk = Test-HttpReady "http://127.0.0.1:$hPort/api/health"
    $wOk = Test-HttpReady "http://127.0.0.1:$wPort"

    Write-Host "后端宿主 (http://127.0.0.1:$hPort) : $(if ($hOk) { '运行中' } else { '未运行' })"
    Write-Host "前端页面 (http://127.0.0.1:$wPort) : $(if ($wOk) { '运行中' } else { '未运行' })"
    if ($state) {
        Write-Host "记录 PID : host=$($state.hostPid), web=$($state.webPid), startedAt=$($state.startedAt)"
    }
}

function Start-Demo {
    if ((Test-HttpReady $HealthUrl) -and (Test-HttpReady $WebUrl)) {
        Write-Host "TenonReport 示例服务已在运行：" -ForegroundColor Cyan
        Write-Host "  前端页面: $WebUrl"
        Write-Host "  后端健康: $HealthUrl"
        if ($OpenBrowser) {
            Start-Process $WebUrl | Out-Null
        }
        return
    }

    foreach ($check in @(@{ Name = '后端'; Port = $HostPort }, @{ Name = '前端'; Port = $WebPort })) {
        $busy = @(Get-ListeningPids $check.Port)
        if ($busy.Count -gt 0) {
            throw "$($check.Name)端口 $($check.Port) 已被占用（PID: $($busy -join ',')）。请先运行 .\scripts\demo.ps1 stop 或改用 -HostPort / -WebPort。"
        }
    }

    New-Item -ItemType Directory -Path $RuntimeDir -Force | Out-Null
    foreach ($log in @($HostOutLog, $HostErrLog, $WebOutLog, $WebErrLog)) {
        if (Test-Path $log) { Remove-Item -Path $log -Force -ErrorAction SilentlyContinue }
    }

    $hostProc = $null
    $webProc = $null
    try {
        Write-Host "[1/2] 启动 .NET 10 示例宿主 ($HostUrl) ..." -ForegroundColor Cyan
        $hostArgs = @(
            'run',
            '--project', (Join-Path $RepoRoot 'samples\TenonReport.Sample.Host\TenonReport.Sample.Host.csproj'),
            '--no-launch-profile',
            '--urls', $HostUrl
        )
        $hostProc = Start-Process -FilePath 'dotnet' `
            -ArgumentList $hostArgs `
            -WorkingDirectory $RepoRoot `
            -WindowStyle Hidden `
            -RedirectStandardOutput $HostOutLog `
            -RedirectStandardError $HostErrLog `
            -PassThru

        $deadline = (Get-Date).AddSeconds(90)
        while ((Get-Date) -lt $deadline) {
            if ($hostProc.HasExited) {
                Show-LogTail 'Host stderr' $HostErrLog
                Show-LogTail 'Host stdout' $HostOutLog
                throw "后端宿主提前退出（退出码 $($hostProc.ExitCode)）。"
            }
            if (Test-HttpReady $HealthUrl) {
                break
            }
            Start-Sleep -Milliseconds 500
        }

        if (-not (Test-HttpReady $HealthUrl)) {
            Show-LogTail 'Host stderr' $HostErrLog
            throw "等待后端健康检查超时：$HealthUrl"
        }

        Write-Host "[2/2] 启动 Vue 3 示例前端 ($WebUrl) ..." -ForegroundColor Cyan
        $prevHostUrl = $env:TENON_HOST_URL
        $env:TENON_HOST_URL = $HostUrl
        try {
            $webCmd = "npm run dev --workspace=tenon-report-sample-web -- --host 127.0.0.1 --port $WebPort --strictPort"
            $webProc = Start-Process -FilePath 'cmd.exe' `
                -ArgumentList @('/c', $webCmd) `
                -WorkingDirectory $RepoRoot `
                -WindowStyle Hidden `
                -RedirectStandardOutput $WebOutLog `
                -RedirectStandardError $WebErrLog `
                -PassThru
        } finally {
            $env:TENON_HOST_URL = $prevHostUrl
        }

        $deadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $deadline) {
            if ($webProc.HasExited) {
                Show-LogTail 'Web stderr' $WebErrLog
                Show-LogTail 'Web stdout' $WebOutLog
                throw "前端开发服务器提前退出（退出码 $($webProc.ExitCode)）。"
            }
            if (Test-HttpReady $WebUrl) {
                break
            }
            Start-Sleep -Milliseconds 500
        }

        if (-not (Test-HttpReady $WebUrl)) {
            Show-LogTail 'Web stderr' $WebErrLog
            throw "等待前端服务就绪超时：$WebUrl"
        }

        $state = [ordered]@{
            hostPid   = $hostProc.Id
            webPid    = $webProc.Id
            hostPort  = $HostPort
            webPort   = $WebPort
            startedAt = (Get-Date).ToString('o')
        }
        $state | ConvertTo-Json | Set-Content -Path $PidFile -Encoding UTF8

        Write-Host ""
        Write-Host "TenonReport 示例已就绪！" -ForegroundColor Green
        Write-Host "  前端页面: $WebUrl"
        Write-Host "  后端健康: $HealthUrl"
        Write-Host "  日志目录: $RuntimeDir"
        Write-Host "  停止命令: .\scripts\demo.ps1 stop  （或双击 stop-demo.cmd）"

        if ($OpenBrowser) {
            Start-Process $WebUrl | Out-Null
        }
    } catch {
        if ($webProc) { Stop-ProcessTree $webProc.Id }
        if ($hostProc) { Stop-ProcessTree $hostProc.Id }
        throw
    }
}

switch ($Action) {
    'start'  { Start-Demo }
    'stop'   { Stop-Demo }
    'status' { Show-Status }
}
