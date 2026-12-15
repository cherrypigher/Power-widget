param(
    [string]$ExePath = 'D:\开关机小组件\dist\定时关机.exe',
    [string]$Label = 'after',
    [int]$Runs = 3,
    [int]$SampleSeconds = 10,
    [switch]$TrayMode
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class PerfWin32 {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "EnumWindows", ExactSpelling = true)] private static extern bool EnumWindowsProcNative(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId", ExactSpelling = true)] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", EntryPoint = "IsWindowVisible", ExactSpelling = true)] private static extern bool IsWindowVisibleNative(IntPtr hWnd);
    public static IntPtr FindWindowByPid(int targetPid) {
        IntPtr best = IntPtr.Zero;
        EnumWindowsProcNative((h, l) => {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == (uint)targetPid) {
                if (best == IntPtr.Zero) best = h;
                if (IsWindowVisibleNative(h)) best = h;
            }
            return true;
        }, IntPtr.Zero);
        return best;
    }
    public static bool IsWindowVisible(IntPtr hWnd) {
        return IsWindowVisibleNative(hWnd);
    }
}
"@

$root = 'D:\开关机小组件'
$accRoot = Join-Path $root ("docs\acceptance\" + $Label)
$appDataDir = Join-Path $env:LOCALAPPDATA 'ShutdownWidget'
$logDir = Join-Path $appDataDir 'logs'
Set-Location $root
. (Join-Path $root 'tools\ui-lib.ps1')

function Log([string]$msg) {
    $line = "[" + (Get-Date).ToString('HH:mm:ss.fff') + "] " + $msg
    [Console]::WriteLine($line)
    if ($script:perfLog) {
        try { [IO.File]::AppendAllText($script:perfLog, $line + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false))) } catch { }
    }
}
function Texts { ((Get-WidgetTextValues) -join ' | ').Replace("`r", ' ').Replace("`n", ' / ') }
function Buttons { (Get-WidgetButtonNames) -join ' | ' }

function Assert-True([bool]$cond, [string]$what) {
    if (-not $cond) { throw "ASSERT FAILED: $what" }
    Log ("  OK " + $what)
}

function Get-WidgetProcesses {
    return @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -eq '定时关机' -or $_.ProcessName -eq 'ShutdownWidget' })
}

function Stop-WidgetProcesses {
    foreach ($p in (Get-WidgetProcesses)) {
        try { $p.Kill() } catch { }
    }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 3000 -and (Get-WidgetProcesses).Count -gt 0) {
        Start-Sleep -Milliseconds 50
    }
    Start-Sleep -Milliseconds 200
}

function Get-WidgetHwnd {
    if (-not $script:widgetPid) { return [IntPtr]::Zero }
    $proc = Get-Process -Id $script:widgetPid -ErrorAction SilentlyContinue
    if (-not $proc) { return [IntPtr]::Zero }
    return [PerfWin32]::FindWindowByPid($script:widgetPid)
}

function Wait-Window([int]$timeoutMs = 15000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        $p = Get-Process -Id $script:widgetPid -ErrorAction SilentlyContinue
        if ($p) {
            $h = [PerfWin32]::FindWindowByPid($script:widgetPid)
            if ($h -ne [IntPtr]::Zero -and [PerfWin32]::IsWindowVisible($h)) { return $sw.ElapsedMilliseconds }
        }
        Start-Sleep -Milliseconds 5
    }
    throw "widget window not created within $timeoutMs ms"
}

function Wait-WindowGone([int]$timeoutMs = 6000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        if (-not (Get-Process -Id $script:widgetPid -ErrorAction SilentlyContinue)) { return $true }
        Start-Sleep -Milliseconds 50
    }
    return $false
}

function Wait-Visible([bool]$visible, [int]$timeoutMs = 5000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        $h = Get-WidgetHwnd
        if ($h -ne [IntPtr]::Zero) {
            $v = [PerfWin32]::IsWindowVisible($h)
            if ($v -eq $visible) { return $sw.ElapsedMilliseconds }
        }
        Start-Sleep -Milliseconds 20
    }
    throw "window visibility did not become $visible within $timeoutMs ms"
}

function Sample-State([string]$name, [int]$seconds) {
    $procs = Get-WidgetProcesses
    if ($procs.Count -ne 1) { throw "expected 1 widget process, found $($procs.Count)" }
    $p = $procs[0]
    $p.Refresh()
    $cpu0 = $p.TotalProcessorTime.TotalMilliseconds
    $ws0 = $p.WorkingSet64
    $maxWs = $ws0
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt ($seconds * 1000)) {
        Start-Sleep -Milliseconds 200
        $p.Refresh()
        if ($p.WorkingSet64 -gt $maxWs) { $maxWs = $p.WorkingSet64 }
    }
    $wall = $sw.Elapsed.TotalMilliseconds
    $p.Refresh()
    $cpu = $p.TotalProcessorTime.TotalMilliseconds - $cpu0
    $wsEnd = $p.WorkingSet64
    Log ("  [EXT] state=$name wall_s=" + [math]::Round($wall / 1000.0, 2) + " cpu_pct_one_core=" + [math]::Round($cpu / $wall * 100.0, 2) + " ws_mb=" + [math]::Round($wsEnd / 1048576.0, 1) + " max_ws_mb=" + [math]::Round($maxWs / 1048576.0, 1))
}

function Read-Perf([string]$path) {
    $h = @{}
    foreach ($line in (Get-Content -LiteralPath $path -Encoding UTF8)) {
        if ($line -match '^([a-z0-9_]+)=(.*)$') { $h[$Matches[1]] = $Matches[2] }
    }
    return $h
}

function Invoke-MiniButton {
    $w = Get-WidgetWindow
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $els = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($els.Count -ne 1) { throw "expected exactly 1 button in mini mode, found " + $els.Count }
    $els[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Dismiss-Notice {
    $out = & python (Join-Path $root 'tools\dismiss-notice.py') 5
    $out | ForEach-Object { Log ("  notice: " + $_) }
    return ($LASTEXITCODE -eq 0)
}

function Invoke-TrayAction([string]$action) {
    $out = & (Join-Path $root 'tools\tray.ps1') -Action $action 2>&1
    $out | ForEach-Object { Log ("  tray: " + $_) }
    return ($LASTEXITCODE -eq 0)
}

function Start-WidgetRun([int]$run) {
    Stop-WidgetProcesses
    if (Test-Path -LiteralPath $appDataDir) { Remove-Item -LiteralPath $appDataDir -Recurse -Force }
    # Pre-seed TrayHintShown so the one-time tray hint toast does not overlap automated tray clicks.
    New-Item -ItemType Directory -Force $appDataDir | Out-Null
    Set-Content -LiteralPath (Join-Path $appDataDir 'settings.json') -Value '{"TrayHintShown": true}' -Encoding UTF8
    $cleanDir = Join-Path $env:TEMP ("sw-perf-clean-" + $PID + "-" + $run)
    $script:cleanDir = $cleanDir
    if (Test-Path -LiteralPath $cleanDir) { Remove-Item -LiteralPath $cleanDir -Recurse -Force }
    New-Item -ItemType Directory -Force $cleanDir | Out-Null
    $exe = Join-Path $cleanDir '定时关机.exe'
    Copy-Item -LiteralPath $ExePath -Destination $exe -Force
    $env:SHUTDOWNWIDGET_PERF_LOG = '1'
    $script:runSw = [System.Diagnostics.Stopwatch]::StartNew()
    $started = Start-Process -FilePath $exe -PassThru
    $script:widgetPid = $started.Id
    $createdMs = Wait-Window 15000
    Log ("  external window_created_ms=" + $createdMs + " (poll granularity 5 ms, includes process start)")
    Start-Sleep -Milliseconds 2000
}

try {
    New-Item -ItemType Directory -Force $accRoot | Out-Null
    $script:perfLog = Join-Path $accRoot 'perf-commands.log'
    Set-Content -LiteralPath $script:perfLog -Value '' -Encoding UTF8
    Log ("================ PERF RUN v1.2 label=" + $Label + " runs=" + $Runs + " sample_s=" + $SampleSeconds + " tray=" + $TrayMode + " ================")
    Assert-True (Test-Path -LiteralPath $ExePath) ("exe exists: " + $ExePath)

    for ($run = 1; $run -le $Runs; $run++) {
        Log ("---------------- RUN " + $run + " ----------------")
        Start-WidgetRun $run
        $runSw = $script:runSw
        Log ("  mini mode buttons: " + (Buttons))
        Sample-State 'mini-idle' $SampleSeconds

        Log "  -> expand via UIA mini button"
        Invoke-MiniButton
        Start-Sleep -Milliseconds 1000
        $expandedTexts = Texts
        Assert-True ($expandedTexts.IndexOf('待设定', [System.StringComparison]::Ordinal) -ge 0) 'expanded idle after clicking mini'
        Sample-State 'expanded-idle' $SampleSeconds

        Log "  -> start 2-minute plan, minimize to mini active"
        Invoke-WidgetButton '预设 30 分钟'
        Start-Sleep -Milliseconds 250
        Set-WidgetEdit '小时' '0'
        Start-Sleep -Milliseconds 250
        Set-WidgetEdit '分钟' '02'
        Start-Sleep -Milliseconds 400
        Invoke-WidgetButton '开始倒计时'
        Start-Sleep -Milliseconds 1500
        $null = Dismiss-Notice
        Start-Sleep -Milliseconds 300
        Assert-True ((Texts).IndexOf('关机倒计时中', [System.StringComparison]::Ordinal) -ge 0) 'countdown running before minimize'
        Invoke-WidgetButton '最小化'
        Start-Sleep -Milliseconds 800
        Sample-State 'mini-active' $SampleSeconds

        Log "  -> expand, cancel, verify no OS plan"
        Invoke-MiniButton
        Start-Sleep -Milliseconds 700
        Invoke-WidgetButton '取消关机'
        Start-Sleep -Milliseconds 1200
        $t = Texts
        Assert-True ($t.IndexOf('距离关机', [System.StringComparison]::Ordinal) -ge 0) 'idle view restored after cancel'
        $p = Start-Process -FilePath "$env:SystemRoot\System32\shutdown.exe" -ArgumentList '/a' -Wait -PassThru -WindowStyle Hidden
        Assert-True ($p.ExitCode -eq 1116) ("external shutdown.exe /a after cancel returns 1116, got " + $p.ExitCode)

        if ($TrayMode) {
            Log "  -> close X (expect hide to tray, process alive)"
            Invoke-WidgetButton '关闭'
            $hideMs = Wait-Visible $false 5000
            Start-Sleep -Milliseconds 300
            Assert-True ((Get-WidgetProcesses).Count -eq 1) 'process stays alive after X (tray background)'
            Log ("  hide_visible_false_ms=" + $hideMs)
            Sample-State 'tray-hidden' $SampleSeconds

            Log "  -> show from tray (UIA tray menu: 显示小组件)"
            $ok = Invoke-TrayAction 'show'
            Assert-True $ok 'tray show action succeeded'
            $showMs = Wait-Visible $true 5000
            Start-Sleep -Milliseconds 1100
            Log ("  show_visible_true_ms=" + $showMs)
            Assert-True ((Get-WidgetProcesses).Count -eq 1) 'still single process after showing from tray'
            $afterShowTexts = Texts
            Log ("  after tray show texts: " + $afterShowTexts)
            Assert-True ($afterShowTexts.IndexOf('距离关机', [System.StringComparison]::Ordinal) -ge 0) 'expanded idle visible after tray show'

            Log "  -> exit via tray menu 退出"
            $ok = Invoke-TrayAction 'exit'
            Assert-True $ok 'tray exit action succeeded'
            $gone = Wait-WindowGone 6000
            Start-Sleep -Milliseconds 300
            Assert-True ((Get-WidgetProcesses).Count -eq 0) 'process exited via tray 退出'
        }
        else {
            Log "  -> close X idle (v1.1 semantics: exits)"
            Invoke-WidgetButton '关闭'
            $gone = Wait-WindowGone 6000
            Start-Sleep -Milliseconds 300
            Assert-True ((Get-WidgetProcesses).Count -eq 0) 'process exited after close (before build)'
        }

        $runDir = Join-Path $accRoot ("run" + $run)
        if (Test-Path -LiteralPath $runDir) { Remove-Item -LiteralPath $runDir -Recurse -Force }
        New-Item -ItemType Directory -Force $runDir | Out-Null
        Start-Sleep -Milliseconds 400
        if (Test-Path -LiteralPath $logDir) {
            Get-ChildItem -LiteralPath $logDir -Filter 'perf-*.txt' | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $runDir -Force }
            if (Test-Path -LiteralPath (Join-Path $logDir 'app.log')) { Copy-Item -LiteralPath (Join-Path $logDir 'app.log') -Destination $runDir -Force }
        }
        foreach ($state in @('mini-idle', 'expanded-idle', 'mini-active', 'tray-hidden')) {
            $f = Join-Path $runDir ("perf-state-" + $state + ".txt")
            if (Test-Path -LiteralPath $f) {
                $h = Read-Perf $f
                Log ("  [PROBE] " + $state + " frames=" + $h['frames'] + " dur=" + $h['duration_s'] + " avg=" + $h['avg_ms'] + " p95=" + $h['p95_ms'] + " cpu%=" + $h['cpu_percent_one_core'] + " alloc_B_s=" + $h['allocated_bytes_per_s'] + " ws=" + $h['working_set_mb'] + " priv=" + $h['private_mb'] + " gcheap=" + $h['gc_heap_mb'])
            }
        }
        Log ("  run total wall_s=" + [math]::Round($runSw.Elapsed.TotalSeconds, 1))
    }
    Log "[DONE] perf scenarios completed."
}
catch {
    Log ("[ERROR] " + $_.Exception.Message)
    Log ("  at: " + $_.InvocationInfo.PositionMessage)
    throw
}
finally {
    Remove-Item Env:SHUTDOWNWIDGET_PERF_LOG -ErrorAction SilentlyContinue
    try {
        $procs = Get-WidgetProcesses
        if ($procs.Count -gt 0) {
            Log "[CLEANUP] killing leftover widget process"
            Stop-WidgetProcesses
        }
        Get-ChildItem -Path $env:TEMP -Filter 'sw-perf-clean-*' -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            try { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue } catch { }
        }
        $p = Start-Process -FilePath "$env:SystemRoot\System32\shutdown.exe" -ArgumentList '/a' -Wait -PassThru -WindowStyle Hidden
        Log ("[CLEANUP] external shutdown /a exit=" + $p.ExitCode)
    }
    catch { }
}
