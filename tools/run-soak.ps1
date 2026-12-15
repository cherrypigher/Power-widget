param(
    [string]$ExePath = 'D:/开关机小组件/dist/定时关机.exe',
    [int]$Minutes = 10,
    [int]$Cycles = 50,
    [int]$IntervalSeconds = 15,
    [string]$Label = 'after-soak'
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
    $script:soakLog = Join-Path $accRoot 'soak-commands.log'
    Set-Content -LiteralPath $script:soakLog -Value '' -Encoding UTF8
    Log ("================ SOAK v1.2 label=" + $Label + " minutes=" + $Minutes + " cycles=" + $Cycles + " ================")
    Get-Process -Name '定时关机','ShutdownWidget' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
    if (Test-Path -LiteralPath $appDataDir) { Remove-Item -LiteralPath $appDataDir -Recurse -Force }
    New-Item -ItemType Directory -Force $appDataDir | Out-Null
    Set-Content -LiteralPath (Join-Path $appDataDir 'settings.json') -Value '{"TrayHintShown": true}' -Encoding UTF8
    $cleanDir = Join-Path $env:TEMP ("sw-soak-clean-" + $PID)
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
    Start-Sleep -Milliseconds 2500
    $startedAt = Get-Date
    Log ("launched pid=" + (Get-WidgetPidProcess).Id + " exe=" + $exe)

    # ---------- Phase A: idle mini soak ----------
    Log "[PHASE A] idle mini soak, sample every " + $IntervalSeconds + "s for " + $Minutes + " min"
    $samples = New-Object System.Collections.ArrayList
    $endA = (Get-Date).AddMinutes($Minutes)
    $idx = 0
    while ((Get-Date) -lt $endA) {
        $idx++
        $m = Get-MemSnapshot
        $el = [int](((Get-Date) - $startedAt).TotalSeconds)
        [void]$samples.Add([pscustomobject]@{ T = $el; Ws = $m.WsMb; Priv = $m.PrivMb; Handles = $m.Handles; Threads = $m.Threads })
        Log ("  t=" + $el + "s mini-idle ws=" + $m.WsMb + "MB priv=" + $m.PrivMb + "MB handles=" + $m.Handles + " threads=" + $m.Threads)
        $remain = [int]($endA - (Get-Date)).TotalMilliseconds
        if ($remain -le 0) { break }
        Start-Sleep -Milliseconds ([Math]::Min($IntervalSeconds * 1000, $remain))
    }
    $appLogMid = Join-Path $logDir 'app.log'
    $unexpected = @()
    if (Test-Path -LiteralPath $appLogMid) {
        $unexpected = @(Get-Content -LiteralPath $appLogMid -Encoding UTF8 | Where-Object { $_ -match 'expanded loaded|mini drag|mini moved|tray-hidden|mode=tray-shown' -and $_ -notmatch 'tray icon ready' })
    }
    if ($unexpected.Count -gt 0) { Log ("  [DISTURBED] unexpected UI activity during idle soak: " + (($unexpected | ForEach-Object { ($_ -replace '^\[[^\]]+\]\s*', '') }) -join ' || ')) } else { Log "  [CLEAN] no UI interaction recorded during idle soak" }
    $baseStart = [Math]::Min(3, [Math]::Max(0, $samples.Count - 1))
    $warm = @($samples | Select-Object -Skip $baseStart | Select-Object -First 5)
    $last = @($samples | Select-Object -Last 3)
    $wsWarm = ($warm | Measure-Object -Property Ws -Average).Average
    $wsLast = ($last | Measure-Object -Property Ws -Average).Average
    $hWarm = ($warm | Measure-Object -Property Handles -Average).Average
    $hLast = ($last | Measure-Object -Property Handles -Average).Average
    $hAll = @($samples | ForEach-Object { $_.Handles })
    $wsGrowth = ($wsLast - $wsWarm) / $wsWarm * 100.0
    Log ("  [PHASE A SUMMARY] ws_warm=" + [math]::Round($wsWarm,1) + "MB ws_last=" + [math]::Round($wsLast,1) + "MB growth=" + [math]::Round($wsGrowth,2) + "% handles_warm=" + [math]::Round($hWarm,1) + " handles_last=" + [math]::Round($hLast,1) + " handles_min=" + ($hAll | Measure-Object -Minimum).Minimum + " handles_max=" + ($hAll | Measure-Object -Maximum).Maximum)
    Assert-True ($wsGrowth -le 5.0) ("soak WS growth <= 5% (actual " + [math]::Round($wsGrowth,2) + "%)")
    $hSpreadPct = if ($hWarm -gt 0) { [math]::Abs($hLast - $hWarm) / $hWarm * 100.0 } else { 0 }
    Assert-True ($hSpreadPct -le 5.0) ("soak handle drift <= 5% (actual " + [math]::Round($hSpreadPct,2) + "%)")
    Assert-True ($hAll.Count -le 0 -or (($hAll | Measure-Object -Maximum).Maximum - ($hAll | Measure-Object -Minimum).Minimum) -le 10) 'soak handle absolute fluctuation <= 10'

    # ---------- Phase B: expand/collapse/hide/show cycles ----------
    Log ("[PHASE B] " + $Cycles + " expand/collapse cycles (every 5th: close X -> hide to tray -> tray show)")
    $before = Get-MemSnapshot
    Log ("  before cycles: ws=" + $before.WsMb + "MB priv=" + $before.PrivMb + "MB handles=" + $before.Handles + " threads=" + $before.Threads)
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
    # leave in mini mode
    if ($expanded) { Invoke-WidgetButton '最小化'; Start-Sleep -Milliseconds 500; $expanded = $false }
    Start-Sleep -Milliseconds 1500
    $after = Get-MemSnapshot
    Log ("  after cycles: ws=" + $after.WsMb + "MB priv=" + $after.PrivMb + "MB handles=" + $after.Handles + " threads=" + $after.Threads + " elapsed_s=" + [math]::Round($cycleSw.Elapsed.TotalSeconds, 1) + " tray_failures=" + $trayFails)
    $wsDeltaPct = ($after.WsMb - $before.WsMb) / $before.WsMb * 100.0
    $hDelta = $after.Handles - $before.Handles
    Log ("  [PHASE B SUMMARY] ws_delta=" + [math]::Round($after.WsMb - $before.WsMb, 1) + "MB (" + [math]::Round($wsDeltaPct, 2) + "%) handle_delta=" + $hDelta + " tray_failures=" + $trayFails)
    Assert-True ($wsDeltaPct -le 5.0) ("after cycles WS growth <= 5% (actual " + [math]::Round($wsDeltaPct, 2) + "%)")
    Assert-True ([Math]::Abs($hDelta) -le 10) ("after cycles handle delta <= 10 (actual " + $hDelta + ")")
    Assert-True ($trayFails -le 2) ("tray show retries bounded (actual " + $trayFails + ")")

    # ---------- teardown via tray exit ----------
    Log "  teardown: hide to tray then tray exit"
    try { Invoke-MiniButton; Start-Sleep -Milliseconds 500; Invoke-WidgetButton '关闭' } catch { Log ("  teardown hide warn: " + $_.Exception.Message) }
    $null = Wait-Hidden 3000
    $null = Tray 'exit'
    Start-Sleep -Milliseconds 1800
    if ((WidgetProcs).Count -gt 0) {
        Log "  tray exit did not close; using tray exit retry once"
        $null = Tray 'exit'
        Start-Sleep -Milliseconds 1500
    }
    if ((WidgetProcs).Count -gt 0) {
        Log "  fallback: Stop-Process"
        Get-Process -Name '定时关机' -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Milliseconds 800
    }
    Log ("  process count after teardown: " + (WidgetProcs).Count)
    Start-Sleep -Milliseconds 500
    if (Test-Path -LiteralPath $logDir) {
        Get-ChildItem -LiteralPath $logDir -Filter 'perf-*.txt' | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $accRoot -Force }
        if (Test-Path -LiteralPath (Join-Path $logDir 'app.log')) { Copy-Item -LiteralPath (Join-Path $logDir 'app.log') -Destination (Join-Path $accRoot 'app.log') -Force }
    }
    foreach ($state in @('mini-idle', 'expanded-idle', 'tray-hidden')) {
        $f = Join-Path $accRoot ("perf-state-" + $state + ".txt")
        if (Test-Path -LiteralPath $f) {
            $h = @{}
            foreach ($line in (Get-Content -LiteralPath $f -Encoding UTF8)) { if ($line -match '^([a-z0-9_]+)=(.*)$') { $h[$Matches[1]] = $Matches[2] } }
            Log ("  [PROBE] " + $state + " frames=" + $h['frames'] + " cpu%=" + $h['cpu_percent_one_core'] + " ws=" + $h['working_set_mb'] + " priv=" + $h['private_mb'] + " gcheap=" + $h['gc_heap_mb'] + " gc_gen0=" + $h['gc_gen0'] + " gc_gen2=" + $h['gc_gen2'] + " handles=" + $h['handles'] + " threads=" + $h['threads'])
        }
    }
    Log "[DONE] soak completed."
}
catch {
    Log ("[ERROR] " + $_.Exception.Message)
    Log ("  at: " + $_.InvocationInfo.PositionMessage)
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
