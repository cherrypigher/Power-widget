$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$root = 'D:\开关机小组件'
$acc = Join-Path $root 'docs\acceptance'
$cleanDir = Join-Path $env:TEMP 'sw-accept-clean'
$exe = Join-Path $cleanDir '定时关机.exe'
$appDataDir = Join-Path $env:LOCALAPPDATA 'ShutdownWidget'
$logDir = Join-Path $appDataDir 'logs'
$idleFile = Join-Path $logDir 'perf-mini-idle.txt'
$activeFile = Join-Path $logDir 'perf-mini-active.txt'
Set-Location $root
. (Join-Path $root 'tools\ui-lib.ps1')

function Log([string]$msg) { Write-Output ("[" + (Get-Date).ToString('HH:mm:ss.fff') + "] " + $msg) }
function Texts { ((Get-WidgetTextValues) -join ' | ').Replace("`r", ' ').Replace("`n", ' / ') }
function Buttons { (Get-WidgetButtonNames) -join ' | ' }
function Assert-True([bool]$cond, [string]$what) {
    if (-not $cond) { throw "ASSERT FAILED: $what" }
    Log ("  OK " + $what)
}
function ExternalAbort {
    $p = Start-Process -FilePath "$env:SystemRoot\System32\shutdown.exe" -ArgumentList '/a' -Wait -PassThru -WindowStyle Hidden
    return $p.ExitCode
}
function WidgetProcessCount {
    return @(Get-Process -Name '定时关机' -ErrorAction SilentlyContinue).Count
}
function Wait-Widget([int]$seconds = 10) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        try { $null = Get-WidgetWindow; return } catch { Start-Sleep -Milliseconds 200 }
    }
    throw "Widget window not ready"
}
function Invoke-Btn([string]$name) {
    Invoke-WidgetButton $name
    Log ("  action: UIA Invoke '" + $name + "'")
}
function Invoke-MiniButton {
    $w = Get-WidgetWindow
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $els = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($els.Count -ne 1) { throw "expected exactly 1 button in mini mode, found " + $els.Count }
    $els[0].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Log ("  action: UIA Invoke mini button '" + $els[0].Current.Name + "'")
}
function Read-Perf([string]$path) {
    $h = @{}
    foreach ($line in (Get-Content -LiteralPath $path -Encoding UTF8)) {
        if ($line -match '^([a-z0-9_]+)=(.*)$') { $h[$Matches[1]] = $Matches[2] }
    }
    return $h
}

try {
    Log "================ PERF RUN v1.1 (packaged exe, SHUTDOWNWIDGET_PERF_LOG=1) ================"
    Log ("exe: " + $exe)
    Assert-True (Test-Path -LiteralPath $exe) 'packaged exe exists in clean folder'
    Assert-True (-not (Test-Path -LiteralPath $appDataDir)) 'app data folder removed before launch (fresh first run)'
    $refresh = (Get-CimInstance Win32_VideoController | Where-Object { $_.CurrentRefreshRate } | Select-Object -First 1)
    Log ("display: " + $refresh.CurrentHorizontalResolution + "x" + $refresh.CurrentVerticalResolution + " @ " + $refresh.CurrentRefreshRate + " Hz (" + $refresh.Name + ")")

    $env:SHUTDOWNWIDGET_PERF_LOG = '1'
    Log "[PERF-LAUNCH] start packaged exe with SHUTDOWNWIDGET_PERF_LOG=1 -> mini idle scene"
    Start-Process -FilePath $exe | Out-Null
    Wait-Widget 15
    $p = Get-WidgetProcess
    Log ("  pid=" + $p.Id + " path=" + $p.Path)
    Log ("  mini idle buttons: " + (Buttons))
    Log "  sampling idle episode for ~12.5 s ..."
    Start-Sleep -Milliseconds 12500
    Log ("  mini idle buttons after sampling: " + (Buttons))

    Log "[PERF-ACTIVE] expand, prepare 2-minute plan, start, minimize -> mini active scene"
    Invoke-MiniButton
    Start-Sleep -Milliseconds 850
    Assert-True ((Texts).IndexOf('待设定', [System.StringComparison]::Ordinal) -ge 0) 'expanded idle after clicking mini'
    Invoke-Btn '预设 30 分钟'
    Start-Sleep -Milliseconds 300
    Set-WidgetEdit '小时' '0'
    Start-Sleep -Milliseconds 300
    Set-WidgetEdit '分钟' '02'
    Start-Sleep -Milliseconds 450
    Invoke-Btn '开始倒计时'
    Start-Sleep -Milliseconds 1800
    $noticeOut = & python (Join-Path $root 'tools\dismiss-notice.py') 5
    $noticeOut | ForEach-Object { Log ("  notice: " + $_) }
    Assert-True ($LASTEXITCODE -eq 0) 'Windows notice dismissed (plan stays active)'
    Start-Sleep -Milliseconds 300
    Assert-True ((Texts).IndexOf('关机倒计时中', [System.StringComparison]::Ordinal) -ge 0) 'countdown running before minimize'
    Log ("  minimize action")
    Invoke-Btn '最小化'
    Start-Sleep -Milliseconds 300
    Log ("  mini active buttons: " + (Buttons))
    Log "  sampling active episode for ~12.5 s ..."
    Start-Sleep -Milliseconds 12500
    Log ("  mini active buttons after sampling: " + (Buttons))

    Log "[PERF-END] expand from mini, cancel, verify cleanup, close"
    Invoke-MiniButton
    Start-Sleep -Milliseconds 850
    Invoke-Btn '取消关机'
    Start-Sleep -Milliseconds 1300
    $t = Texts; Log ("  after cancel texts: " + $t)
    Assert-True ($t.IndexOf('距离关机', [System.StringComparison]::Ordinal) -ge 0) 'idle view restored after cancel'
    Assert-True ($t.IndexOf('00:02:00', [System.StringComparison]::Ordinal) -ge 0) 'preview restored after cancel'
    $code = ExternalAbort
    Log ("  external shutdown.exe /a after cancel: exit=" + $code + " (expect 1116)")
    Assert-True ($code -eq 1116) 'no OS shutdown plan remains'
    $logTail = (Get-Content -LiteralPath (Join-Path $logDir 'app.log') -Encoding UTF8 | Select-Object -Last 10) -join "`n"
    Log ("  app.log tail: " + ($logTail -replace "`r?`n", ' || '))
    Invoke-Btn '关闭'
    Start-Sleep -Milliseconds 2200
    $cnt = WidgetProcessCount
    Log ("  process count after close: " + $cnt)
    Assert-True ($cnt -eq 0) 'app exited (perf files flushed on close)'
    $code = ExternalAbort
    Log ("  external shutdown.exe /a after close: exit=" + $code + " (expect 1116)")
    Assert-True ($code -eq 1116) 'no OS plan remains after close'

    Assert-True (Test-Path -LiteralPath $idleFile) 'perf-mini-idle.txt written'
    Assert-True (Test-Path -LiteralPath $activeFile) 'perf-mini-active.txt written'
    Copy-Item -LiteralPath $idleFile -Destination (Join-Path $acc 'perf-mini-idle.txt') -Force
    Copy-Item -LiteralPath $activeFile -Destination (Join-Path $acc 'perf-mini-active.txt') -Force

    Log "---- perf-mini-idle.txt ----"
    Get-Content -LiteralPath $idleFile -Encoding UTF8 | ForEach-Object { Log ("  " + $_) }
    Log "---- perf-mini-active.txt ----"
    Get-Content -LiteralPath $activeFile -Encoding UTF8 | ForEach-Object { Log ("  " + $_) }

    $idle = Read-Perf $idleFile
    $active = Read-Perf $activeFile
    Assert-True ($idle['scene'] -eq 'idle') 'idle perf scene=idle'
    Assert-True ([int]$idle['frames'] -ge 1500) ("idle frames sampled (>=1500): " + $idle['frames'])
    Assert-True ([double]$idle['duration_s'] -ge 10) ("idle episode >= 10 s: " + $idle['duration_s'])
    Assert-True ([int]$idle['over_33ms_frames'] -eq 0) ("idle frames over 33 ms == 0: " + $idle['over_33ms_frames'])
    Assert-True ([double]$idle['p95_ms'] -le 18) ("idle p95 frame interval <= 18 ms (smooth threshold, 240 Hz frame ~4.17 ms): " + $idle['p95_ms'])
    Assert-True ($active['scene'] -eq 'active') 'active perf scene=active'
    Assert-True ([int]$active['frames'] -ge 1500) ("active frames sampled (>=1500): " + $active['frames'])
    Assert-True ([double]$active['duration_s'] -ge 10) ("active episode >= 10 s: " + $active['duration_s'])
    Assert-True ([int]$active['over_33ms_frames'] -eq 0) ("active frames over 33 ms == 0: " + $active['over_33ms_frames'])
    Assert-True ([double]$active['p95_ms'] -le 18) ("active p95 frame interval <= 18 ms: " + $active['p95_ms'])
    Log "[DONE] All perf checks passed."
}
catch {
    Log ("[ERROR] " + $_.Exception.Message)
    Log ("  at: " + $_.InvocationInfo.PositionMessage)
    throw
}
finally {
    Remove-Item Env:SHUTDOWNWIDGET_PERF_LOG -ErrorAction SilentlyContinue
    try {
        if ((WidgetProcessCount) -gt 0) {
            Log "[CLEANUP] widget still running; trying UI cancel / close"
            try {
                $b = Buttons
                $parts = @($b -split ' \| ' | Where-Object { $_ })
                if ($parts.Count -eq 1 -and $b.IndexOf('定时关机 ·', [System.StringComparison]::Ordinal) -ge 0) {
                    Invoke-MiniButton
                    Start-Sleep -Milliseconds 800
                    $b = Buttons
                }
                if ($b.IndexOf('取消关机并退出', [System.StringComparison]::Ordinal) -ge 0) {
                    Invoke-WidgetButton '取消关机并退出'
                    Log "  cleanup: confirmed close via overlay (cancel + exit)"
                    Start-Sleep -Milliseconds 1500
                } else {
                    if ($b.IndexOf('继续倒计时', [System.StringComparison]::Ordinal) -ge 0) {
                        try { Invoke-WidgetButton '继续倒计时'; Start-Sleep -Milliseconds 300 } catch {}
                    }
                    if ($b.IndexOf('取消关机', [System.StringComparison]::Ordinal) -ge 0) {
                        try { Invoke-WidgetButton '取消关机'; Log "  cleanup: cancelled via UI"; Start-Sleep -Milliseconds 1200 } catch {}
                    }
                    try {
                        $b2 = Buttons
                        if ($b2.IndexOf('关闭', [System.StringComparison]::Ordinal) -ge 0) {
                            Invoke-WidgetButton '关闭'
                            Log "  cleanup: closed via UI"
                            Start-Sleep -Milliseconds 900
                        }
                    } catch {}
                }
            } catch {
                Log ("  cleanup UI error: " + $_.Exception.Message)
            }
            Start-Sleep -Milliseconds 800
            if ((WidgetProcessCount) -gt 0) {
                $code = ExternalAbort
                Log ("  cleanup: external shutdown /a exit=" + $code)
                Get-Process -Name '定时关机' -ErrorAction SilentlyContinue | Stop-Process -Force
                Log "  cleanup: stopped test process"
            }
        }
    } catch {
        Log ("  cleanup error: " + $_.Exception.Message)
    }
}
