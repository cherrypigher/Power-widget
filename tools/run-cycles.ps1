param(
    [string]$ExePath = 'D://开关机小组件//dist//定时关机.exe',
    [int]$Cycles = 50,
    [string]$Label = 'after-cycles'
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$root = 'D:/开关机小组件'
$accRoot = Join-Path $root ("docs\acceptance\" + $Label)
$appDataDir = Join-Path $env:LOCALAPPDATA 'ShutdownWidget'
$logDir = Join-Path $appDataDir 'logs'
Set-Location $root
. (Join-Path $root 'tools\ui-lib.ps1')

$script:soakLog = $null
function Log([string]$msg) {
    $line = "[" + (Get-Date).ToString('HH:mm:ss.fff') + "] " + $msg
    [Console]::WriteLine($line)
    if ($script:soakLog) {
        try { [IO.File]::AppendAllText($script:soakLog, $line + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false))) } catch { }
    }
}
function Assert-True([bool]$cond, [string]$what) {
    if (-not $cond) { throw "ASSERT FAILED: $what" }
    Log ("  OK " + $what)
}
function WidgetProcs { return @(Get-Process -Name '定时关机' -ErrorAction SilentlyContinue) }
function Get-WidgetPidProcess { return (Get-Process -Name '定时关机' -ErrorAction SilentlyContinue | Select-Object -First 1) }
function Invoke-MiniButton {
    $w = Get-WidgetWindow
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $els = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($els.Count -ne 1) { throw "expected exactly 1 button in mini mode, found " + $els.Count }
    $els[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Get-MemSnapshot {
    $p = Get-WidgetPidProcess
    $p.Refresh()
    return [pscustomobject]@{
        WsMb = [math]::Round($p.WorkingSet64 / 1048576.0, 1)
        PrivMb = [math]::Round($p.PrivateMemorySize64 / 1048576.0, 1)
        Handles = $p.HandleCount
        Threads = $p.Threads.Count
    }
}
function Tray([string]$action) {
    $o = & (Join-Path $root 'tools\tray.ps1') -Action $action 2>&1
    $code = $LASTEXITCODE
    if ($code -ne 0) { Log ("  tray " + $action + " FAILED: " + (($o | ForEach-Object { "$_" }) -join ' | ')) }
    return ($code -eq 0)
}
function Wait-Hidden([int]$ms = 4000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) {
        $p = Get-WidgetPidProcess
        if ($p -and $p.MainWindowHandle -eq [IntPtr]::Zero) { return $true }
        Start-Sleep -Milliseconds 50
    }
    return $false
}
function Wait-Visible([int]$ms = 4000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) {
        $p = Get-WidgetPidProcess
        if ($p -and $p.MainWindowHandle -ne [IntPtr]::Zero) { return $true }
        Start-Sleep -Milliseconds 50
    }
    return $false
}

try {
    New-Item -ItemType Directory -Force $accRoot | Out-Null
    $script:soakLog = Join-Path $accRoot 'cycles-commands.log'
    Set-Content -LiteralPath $script:soakLog -Value '' -Encoding UTF8
    Log ("================ CYCLES v1.2 label=" + $Label + " cycles=" + $Cycles + " ================")
    Get-Process -Name '定时关机','ShutdownWidget' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    if (Test-Path -LiteralPath $appDataDir) { Remove-Item -LiteralPath $appDataDir -Recurse -Force }
    New-Item -ItemType Directory -Force $appDataDir | Out-Null
    Set-Content -LiteralPath (Join-Path $appDataDir 'settings.json') -Value '{"TrayHintShown": true}' -Encoding UTF8
    $cleanDir = Join-Path $env:TEMP ("sw-cycles-clean-" + $PID)
    if (Test-Path -LiteralPath $cleanDir) { Remove-Item -LiteralPath $cleanDir -Recurse -Force }
    New-Item -ItemType Directory -Force $cleanDir | Out-Null
    $exe = Join-Path $cleanDir '定时关机.exe'
    Copy-Item -LiteralPath $ExePath -Destination $exe -Force
    $env:SHUTDOWNWIDGET_PERF_LOG = '1'
    Start-Process -FilePath $exe | Out-Null
    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline) {
        try { $null = Get-WidgetWindow; break } catch { Start-Sleep -Milliseconds 300 }
    }
    & python (Join-Path $root 'tools\mouse.py') move 1200 1200 | Out-Null
    Start-Sleep -Milliseconds 3500
    Log ("launched pid=" + (Get-WidgetPidProcess).Id + " exe=" + $exe)

    $appLogPath = Join-Path $logDir 'app.log'
    $logBefore = 0
    if (Test-Path -LiteralPath $appLogPath) { $logBefore = @(Get-Content -LiteralPath $appLogPath -Encoding UTF8).Count }
    Log ("[CYCLES] " + $Cycles + " expand/collapse cycles (every 5th: close X -> hide to tray -> tray show)")
    $base = Get-MemSnapshot
    Log ("  baseline mini-idle: ws=" + $base.WsMb + "MB priv=" + $base.PrivMb + "MB handles=" + $base.Handles + " threads=" + $base.Threads)
    $expanded = $false
    $trayFails = 0
    $cycleSw = [System.Diagnostics.Stopwatch]::StartNew()
    for ($i = 1; $i -le $Cycles; $i++) {
        if (-not $expanded) {
            Invoke-MiniButton
            Start-Sleep -Milliseconds 260
            $expanded = $true
        }
        if (($i % 5) -eq 0) {
            $okHide = $true
            try { Invoke-WidgetButton '关闭' } catch { $okHide = $false }
            if ($okHide -and (Wait-Hidden 3000)) {
                $okShow = Tray 'show'
                if ($okShow -and (Wait-Visible 3000)) {
                    Start-Sleep -Milliseconds 260
                    $expanded = $true
                } else {
                    $trayFails++
                    Log ("  cycle " + $i + ": tray show failed; retrying")
                    if (Tray 'show') { $null = Wait-Visible 3000; Start-Sleep -Milliseconds 260 }
                }
            } else {
                $expanded = $false
            }
        } else {
            Invoke-WidgetButton '最小化'
            Start-Sleep -Milliseconds 220
            $expanded = $false
        }
        if (($i % 10) -eq 0) {
            $m = Get-MemSnapshot
            Log ("  cycle " + $i + "/" + $Cycles + " ws=" + $m.WsMb + "MB priv=" + $m.PrivMb + "MB handles=" + $m.Handles + " threads=" + $m.Threads)
        }
    }
    $cycleSw.Stop()
    if ($expanded) { Invoke-WidgetButton '最小化'; Start-Sleep -Milliseconds 500; $expanded = $false }
    Start-Sleep -Milliseconds 1500
    $after = Get-MemSnapshot
    Log ("  after cycles: ws=" + $after.WsMb + "MB priv=" + $after.PrivMb + "MB handles=" + $after.Handles + " threads=" + $after.Threads + " elapsed_s=" + [math]::Round($cycleSw.Elapsed.TotalSeconds, 1) + " tray_failures=" + $trayFails)
    $wsDeltaPct = ($after.WsMb - $base.WsMb) / $base.WsMb * 100.0
    $hDelta = $after.Handles - $base.Handles
    Log ("  [CYCLES SUMMARY] ws_delta=" + [math]::Round($after.WsMb - $base.WsMb, 1) + "MB (" + [math]::Round($wsDeltaPct, 2) + "%) handle_delta=" + $hDelta + " tray_failures=" + $trayFails)
    $logAfter = @(Get-Content -LiteralPath $appLogPath -Encoding UTF8 | Select-Object -Skip $logBefore)
    $expCount = @($logAfter | Where-Object { $_ -match 'expanded loaded' }).Count
    $hideCount = @($logAfter | Where-Object { $_ -match 'tray-hidden' }).Count
    $showCount = @($logAfter | Where-Object { $_ -match 'mode=tray-shown' }).Count
    $dragCount = @($logAfter | Where-Object { $_ -match 'mini drag started' }).Count
    Log ("  app.log during cycles: expanded_loaded=" + $expCount + " tray_hidden=" + $hideCount + " tray_shown=" + $showCount + " mini_drags=" + $dragCount + " (expected drags=0, hidden/shown=" + [int]($Cycles / 5) + ")")
    Assert-True ($wsDeltaPct -le 5.0) ("after cycles WS growth <= 5% (actual " + [math]::Round($wsDeltaPct, 2) + "%)")
    Assert-True ([Math]::Abs($hDelta) -le 10) ("after cycles handle delta <= 10 (actual " + $hDelta + ")")
    Assert-True ($trayFails -le 2) ("tray show retries bounded (actual " + $trayFails + ")")
    Assert-True ($dragCount -eq 0) ("no manual drag during cycles (actual " + $dragCount + ")")

    Log "  teardown: expand, close X (hide), tray exit"
    try { Invoke-MiniButton; Start-Sleep -Milliseconds 500; Invoke-WidgetButton '关闭' } catch { Log ("  teardown hide warn: " + $_.Exception.Message) }
    $null = Wait-Hidden 3000
    $null = Tray 'exit'
    Start-Sleep -Milliseconds 1800
    if ((WidgetProcs).Count -gt 0) { $null = Tray 'exit'; Start-Sleep -Milliseconds 1500 }
    if ((WidgetProcs).Count -gt 0) { Get-Process -Name '定时关机' -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Milliseconds 800 }
    Log ("  process count after teardown: " + (WidgetProcs).Count)
    Start-Sleep -Milliseconds 500
    if (Test-Path -LiteralPath $logDir) {
        Get-ChildItem -LiteralPath $logDir -Filter 'perf-*.txt' | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $accRoot -Force }
        if (Test-Path -LiteralPath (Join-Path $logDir 'app.log')) { Copy-Item -LiteralPath (Join-Path $logDir 'app.log') -Destination (Join-Path $accRoot 'app.log') -Force }
    }
    Log "[DONE] cycles completed."
}
catch {
    Log ("[ERROR] " + $_.Exception.Message)
    throw
}
finally {
    $env:SHUTDOWNWIDGET_PERF_LOG = ''
    try {
        if ((WidgetProcs).Count -gt 0) {
            Log "[CLEANUP] stopping leftover widget process"
            Get-Process -Name '定时关机' -ErrorAction SilentlyContinue | Stop-Process -Force
        }
    } catch { }
}
