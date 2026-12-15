$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$root = 'D:\开关机小组件'
$acc = Join-Path $root 'docs\acceptance'
$cleanDir = Join-Path $env:TEMP 'sw-accept-clean'
if (Test-Path -LiteralPath $cleanDir) { Remove-Item -LiteralPath $cleanDir -Recurse -Force }
New-Item -ItemType Directory -Path $cleanDir -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'dist\定时关机.exe') -Destination (Join-Path $cleanDir '定时关机.exe') -Force
$exe = Join-Path $cleanDir '定时关机.exe'
$logFile = Join-Path $env:LOCALAPPDATA 'ShutdownWidget\logs\app.log'
$settingsFile = Join-Path $env:LOCALAPPDATA 'ShutdownWidget\settings.json'
Set-Location $root
. (Join-Path $root 'tools\ui-lib.ps1')

function Log([string]$msg) { Write-Output ("[" + (Get-Date).ToString('HH:mm:ss.fff') + "] " + $msg) }
function Texts { ((Get-WidgetTextValues) -join ' | ').Replace("`r", ' ').Replace("`n", ' / ') }
function Buttons { (Get-WidgetButtonNames) -join ' | ' }
function Shot([string]$name, [string]$mode = 'card') {
    & python (Join-Path $root 'tools\shot.py') (Join-Path $acc $name) $mode | Out-Null
    Log ("  screenshot -> docs/acceptance/" + $name + " (" + $mode + ")")
}
function LogCount { return @(Get-Content -LiteralPath $logFile -Encoding UTF8).Count }
function NewLog([int]$skip) {
    $lines = @(Get-Content -LiteralPath $logFile -Encoding UTF8 | Select-Object -Skip $skip)
    return (($lines | ForEach-Object { $_ -replace '^\[[^\]]+\]\s*', '' }) -join "`n")
}
function Assert-Contains([string]$haystack, [string]$needle, [string]$what) {
    if ($haystack.IndexOf($needle, [System.StringComparison]::Ordinal) -lt 0) {
        throw "ASSERT FAILED ($what): expected '$needle' in '$haystack'"
    }
    Log ("  OK " + $what + " contains '" + $needle + "'")
}
function Assert-NotContains([string]$haystack, [string]$needle, [string]$what) {
    if ($haystack.IndexOf($needle, [System.StringComparison]::Ordinal) -ge 0) {
        throw "ASSERT FAILED ($what): did not expect '$needle' in '$haystack'"
    }
    Log ("  OK " + $what + " does not contain '" + $needle + "'")
}
function Assert-True([bool]$cond, [string]$what) {
    if (-not $cond) { throw "ASSERT FAILED: $what" }
    Log ("  OK " + $what)
}
function Assert-Near([double]$actual, [double]$expected, [double]$tol, [string]$what) {
    if ([Math]::Abs($actual - $expected) -gt $tol) {
        throw "ASSERT FAILED ($what): actual $actual expected $expected +-$tol"
    }
    Log ("  OK " + $what + ": " + $actual + " ~ " + $expected + " (+-" + $tol + ")")
}
function Get-ButtonEnabled([string]$name) {
    foreach ($el in (Find-WidgetElements $name)) {
        if ($el.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') { return [bool]$el.Current.IsEnabled }
    }
    throw "Button not found: $name"
}
function ExternalAbort {
    $p = Start-Process -FilePath "$env:SystemRoot\System32\shutdown.exe" -ArgumentList '/a' -Wait -PassThru -WindowStyle Hidden
    return $p.ExitCode
}
function WidgetProcessCount {
    return @(Get-Process -Name '定时关机' -ErrorAction SilentlyContinue).Count
}
function Test-WidgetVisible {
    $p = Get-Process -Name '定时关机' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $p) { return $false }
    return ($p.MainWindowHandle -ne [IntPtr]::Zero)
}
function Tray([string]$action) {
    $o = & (Join-Path $root 'tools\tray.ps1') -Action $action 2>&1
    $code = $LASTEXITCODE
    Log ("  tray " + $action + " -> exit=" + $code + " " + (($o | ForEach-Object { "$_" }) -join ' | '))
    if ($code -ne 0) { throw ("tray action failed: " + $action) }
}
function Wait-Widget([int]$seconds = 10) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        try { $null = Get-WidgetWindow; return } catch { Start-Sleep -Milliseconds 300 }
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
function Get-Rect {
    $line = (& python (Join-Path $root 'tools\rect.py') | Select-Object -Last 1)
    if ($line -match '^\((-?\d+),\s*(-?\d+),\s*(-?\d+),\s*(-?\d+)\)$') {
        $l = [int]$Matches[1]; $t = [int]$Matches[2]; $r = [int]$Matches[3]; $b = [int]$Matches[4]
        return @{ Left = $l; Top = $t; Right = $r; Bottom = $b; Width = ($r - $l); Height = ($b - $t); Text = $line }
    }
    throw "rect parse failed: $line"
}
function Format-Rect($r) {
    return ("(" + $r.Left + "," + $r.Top + "," + $r.Right + "," + $r.Bottom + ") " + $r.Width + "x" + $r.Height)
}
function Mouse([string[]]$a) {
    $o = & python (Join-Path $root 'tools\mouse.py') @a
    Log ("  mouse " + ($a -join ' ') + ": " + (($o | Select-Object -Last 1)))
}
function Click-At([int]$x, [int]$y) { Mouse @('click', "$x", "$y") }
function Hover-At([int]$x, [int]$y) { Mouse @('hover', "$x", "$y") }
function Down-At([int]$x, [int]$y) { Mouse @('down', "$x", "$y") }
function Up-At([int]$x, [int]$y) { Mouse @('up', "$x", "$y") }
function Drag-Mouse([int]$x1, [int]$y1, [int]$x2, [int]$y2) { Mouse @('drag', "$x1", "$y1", "$x2", "$y2") }
function PixDiff([string]$a, [string]$b, [double]$circle = 0, [int]$threshold = 20) {
    $out = & python (Join-Path $root 'tools\pixdiff.py') (Join-Path $acc $a) (Join-Path $acc $b) '--threshold' "$threshold" '--circle' "$circle"
    $changed = -1; $max = -1; $bbox = ''
    foreach ($line in $out) {
        if ($line -match 'changed_pixels=(\d+)\s+max_diff=(\d+)\s+bbox=(.*)$') {
            $changed = [int]$Matches[1]; $max = [int]$Matches[2]; $bbox = $Matches[3]
        }
    }
    Log ("  pixdiff " + $a + " vs " + $b + " circle=" + $circle + " threshold=" + $threshold + ": changed_pixels=" + $changed + " max_diff=" + $max + " bbox=" + $bbox)
    return @{ Changed = $changed; Max = $max }
}
function Read-Settings { return (Get-Content -LiteralPath $settingsFile -Raw -Encoding UTF8) }
function Get-SettingNumber([string]$json, [string]$name) {
    if ($json -match ('"' + $name + '":\s*(-?[0-9]+(?:\.[0-9]+)?(?:[eE][-+]?[0-9]+)?)')) {
        return [double]::Parse($Matches[1], [System.Globalization.CultureInfo]::InvariantCulture)
    }
    throw "setting $name not found in: $json"
}
function Compress-Json([string]$json) { return ($json -replace "`r?`n", ' ' -replace '\s+', ' ') }

try {
    Log "================ ACCEPTANCE RUN v1.2 (real packaged exe, safe tests only) ================"
    Log ("exe: " + $exe)
    Log ("app data log: " + $logFile)
    Log ("settings: " + $settingsFile)
    Assert-True (Test-Path -LiteralPath $exe) 'packaged exe exists in clean folder'
    $cleanFiles = @(Get-ChildItem -LiteralPath $cleanDir -File)
    Log ("  clean folder files: " + (($cleanFiles | ForEach-Object { $_.Name + '(' + $_.Length + ')' }) -join ', '))
    Assert-True ($cleanFiles.Count -eq 1) 'clean folder contains only the single exe'
    $appDataDir = Join-Path $env:LOCALAPPDATA 'ShutdownWidget'
    if (Test-Path -LiteralPath $appDataDir) { Remove-Item -LiteralPath $appDataDir -Recurse -Force }
    Assert-True (-not (Test-Path -LiteralPath $appDataDir)) 'app data folder removed before launch (true first run)'
    $env:SHUTDOWNWIDGET_PERF_LOG = ''

    # ---------- Launch (default mini circle) ----------
    Log "[LAUNCH] Start-Process packaged exe (clean state) -> expect default mini circle"
    Start-Process -FilePath $exe | Out-Null
    Wait-Widget 15
    Start-Sleep -Milliseconds 1400
    $p = Get-WidgetProcess
    Log ("  pid=" + $p.Id + " processName=" + $p.ProcessName + " path=" + $p.Path)
    Assert-True ($p.Path -eq $exe) 'process runs from clean-folder exe'
    Mouse @('move', '1200', '1200')
    Start-Sleep -Milliseconds 350
    $r = Get-Rect
    Log ("  window rect (physical px @150%): " + (Format-Rect $r))
    Assert-Near $r.Width 192 2 'F1 default mini window width 128 DIP = 192 px'
    Assert-Near $r.Height 192 2 'F1 default mini window height 128 DIP = 192 px'
    $b = Buttons; $t = Texts
    Log ("  mini buttons: " + $b)
    Log ("  mini texts: [" + $t + "]")
    Assert-Contains $b '定时关机 · 待设定 · 点击展开' 'F1 mini button automation name = idle tooltip'
    Assert-True ([string]::IsNullOrWhiteSpace($t)) 'F1 expanded texts are not present in mini mode'
    $tail = (Get-Content -LiteralPath $logFile -Encoding UTF8 | Select-Object -Last 5) -join "`n"
    Log ("  app.log tail: " + ($tail -replace "`r?`n", ' || '))
    Assert-Contains $tail 'mode=mini' 'F1 app starts in mini mode'
    Assert-Contains $tail 'anchorLeft=1303 anchorTop=-18' 'F1 default anchor from work area (1707-404, 0-18)'
    Shot '01-mini-default-idle.png' 'window'
    Start-Sleep -Milliseconds 950
    Shot '02-mini-idle-later.png' 'window'
    $pd = PixDiff '01-mini-default-idle.png' '02-mini-idle-later.png' 78 20
    Assert-True ($pd.Changed -ge 600) ("F6 idle scene animates inside the circle: changed_pixels=" + $pd.Changed + " (>= 600)")

    # ---------- F2 click mini -> expand ----------
    Log "[F2] Real mouse click on mini circle -> expand to full widget"
    $cx = [int](($r.Left + $r.Right) / 2); $cy = [int](($r.Top + $r.Bottom) / 2)
    $lc = LogCount
    Click-At $cx $cy
    Start-Sleep -Milliseconds 950
    $r2 = Get-Rect
    Log ("  expanded rect: " + (Format-Rect $r2))
    Assert-Near $r2.Width 630 2 'F2 expanded width 420 DIP = 630 px'
    Assert-Near $r2.Height 810 2 'F2 expanded height 540 DIP = 810 px'
    $b = Buttons; $t = Texts
    Log ("  buttons: " + $b)
    Log ("  texts: " + $t)
    Assert-Contains $b '最小化' 'F2 minimize button present in expanded header'
    Assert-Contains $b '置顶开关' 'F2 pin button present'
    Assert-Contains $b '关闭' 'F2 close button present'
    Assert-Contains $t '定时关机' 'T1 title'
    Assert-Contains $t '距离关机' 'T1 eyebrow'
    Assert-Contains $t '待设定' 'T1 pill'
    Assert-Contains $t '00:30:00' 'T1 default preview'
    Assert-Contains $t '预计 ' 'T1 target preview'
    Assert-Contains $t '开始倒计时' 'T1 start button'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=expanded' 'F2 app log mode=expanded'
    Shot '03-expanded-with-minimize.png' 'card'

    # ---------- F3 minimize button -> mini ----------
    Log "[F3] Minimize button collapses the widget back to the mini circle"
    $lc = LogCount
    Invoke-Btn '最小化'
    Start-Sleep -Milliseconds 950
    $r3 = Get-Rect
    Log ("  mini rect: " + (Format-Rect $r3))
    Assert-Near $r3.Width 192 2 'F3 collapsed mini width'
    Assert-Near $r3.Height 192 2 'F3 collapsed mini height'
    $b = Buttons; $t = Texts
    Log ("  mini buttons: " + $b); Log ("  mini texts: [" + $t + "]")
    Assert-Contains $b '定时关机 · 待设定 · 点击展开' 'F3 mini tooltip back to idle'
    Assert-NotContains $t '开始倒计时' 'F3 expanded start button text hidden'
    Assert-NotContains $t '距离关机' 'F3 expanded eyebrow hidden'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=mini' 'F3 app log mode=mini'
    Mouse @('move', '1200', '1200')
    Start-Sleep -Milliseconds 500
    Shot '04-mini-after-collapse.png' 'window'

    # ---------- F4 drag mini ----------
    Log "[F4] Real mouse drag moves the mini circle and persists the anchor"
    $r = Get-Rect
    $cx = [int](($r.Left + $r.Right) / 2); $cy = [int](($r.Top + $r.Bottom) / 2)
    $tx = $cx - 300; $ty = $cy + 200
    $lc = LogCount
    Drag-Mouse $cx $cy $tx $ty
    Start-Sleep -Milliseconds 350
    $r4 = Get-Rect
    Log ("  dragged mini rect: " + (Format-Rect $r4))
    Assert-Near $r4.Left ($r.Left - 300) 4 'F4 mini moved left -300 px'
    Assert-Near $r4.Top ($r.Top + 200) 4 'F4 mini moved top +200 px'
    Assert-Near $r4.Width 192 2 'F4 still mini after drag (no accidental expand)'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mini drag started' 'F4 drag threshold started a drag'
    Assert-Contains $nl 'mini moved' 'F4 drag completed'
    Assert-NotContains $nl 'mode=expanded' 'F4 drag did not trigger expand'
    $s = Read-Settings
    Log ("  settings.json: " + (Compress-Json $s))
    $sLeft = Get-SettingNumber $s 'Left'; $sTop = Get-SettingNumber $s 'Top'
    Assert-Near $sLeft ($r4.Left / 1.5 - 14.0) 1.2 'F4 settings Left ~ anchor from dragged mini'
    Assert-Near $sTop ($r4.Top / 1.5 - 14.0) 1.2 'F4 settings Top ~ anchor from dragged mini'
    Assert-Contains $s '"Topmost": true' 'F4 topmost preserved'
    Shot '05-mini-dragged.png' 'window'

    Log "[F4b] Real mouse click on dragged mini -> expands at dragged anchor"
    $cx = [int](($r4.Left + $r4.Right) / 2); $cy = [int](($r4.Top + $r4.Bottom) / 2)
    $lc = LogCount
    Click-At $cx $cy
    Start-Sleep -Milliseconds 950
    $r5 = Get-Rect
    Log ("  expanded rect: " + (Format-Rect $r5))
    Assert-Near $r5.Width 630 2 'F4b expanded width'
    Assert-Near $r5.Height 810 2 'F4b expanded height'
    Assert-Near $r5.Left ($sLeft * 1.5) 2.5 'F4b expanded left matches saved anchor'
    Assert-Near $r5.Top ($sTop * 1.5) 2.5 'F4b expanded top matches saved anchor'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=expanded' 'F4b app log mode=expanded'
    Assert-Contains (Texts) '待设定' 'F4b expanded idle view'
    Shot '06-expanded-at-dragged-anchor.png' 'card'

    Log "[F4c] UIA minimize again -> mini returns to the same dragged spot; click expands again"
    $lc = LogCount
    Invoke-Btn '最小化'
    Start-Sleep -Milliseconds 950
    $r6 = Get-Rect
    Log ("  mini rect: " + (Format-Rect $r6))
    Assert-Near $r6.Left $r4.Left 3 'F4c mini returns to dragged left'
    Assert-Near $r6.Top $r4.Top 3 'F4c mini returns to dragged top'
    Assert-Near $r6.Width 192 2 'F4c mini width'
    $nl = NewLog $lc
    Assert-Contains $nl 'mode=mini' 'F4c app log mode=mini'
    $cx = [int](($r6.Left + $r6.Right) / 2); $cy = [int](($r6.Top + $r6.Bottom) / 2)
    Click-At $cx $cy
    Start-Sleep -Milliseconds 950
    $r7 = Get-Rect
    Log ("  expanded rect: " + (Format-Rect $r7))
    Assert-Near $r7.Width 630 2 'F4c expanded again for T1-T4'
    Assert-Near $r7.Left $r5.Left 2 'F4c expanded at same anchor left'
    Assert-Near $r7.Top $r5.Top 2 'F4c expanded at same anchor top'
    Assert-Contains (Texts) '00:30:00' 'T1 default preview still 00:30:00'

    # ---------- T2 preset + custom input ----------
    Log "[T2] Preset and custom input"
    Invoke-Btn '预设 1 小时'
    Start-Sleep -Milliseconds 450
    $t = Texts; Log ("  after preset 1h: " + $t)
    Assert-Contains $t '01:00:00' 'T2 preset 1h preview'
    Set-WidgetEdit '分钟' '25'
    Start-Sleep -Milliseconds 500
    $t = Texts; Log ("  after minute=25: " + $t)
    if ($t.IndexOf('01:25:00', [System.StringComparison]::Ordinal) -lt 0) {
        Log "  retry: re-enter via preset 30 then hour=1, minute=25"
        Invoke-Btn '预设 30 分钟'
        Start-Sleep -Milliseconds 300
        Set-WidgetEdit '小时' '1'
        Start-Sleep -Milliseconds 350
        Set-WidgetEdit '分钟' '25'
        Start-Sleep -Milliseconds 500
        $t = Texts; Log ("  after retry: " + $t)
    }
    Assert-Contains $t '01:25:00' 'T2 custom preview'
    Focus-WidgetButton '开始倒计时'
    Start-Sleep -Milliseconds 250
    Shot '07-custom-1h25m.png' 'card'

    # ---------- T3 validation ----------
    Log "[T3] Validation: hours=24"
    Set-WidgetEdit '小时' '24'
    Start-Sleep -Milliseconds 500
    $t = Texts; Log ("  texts: " + $t)
    Assert-Contains $t '--:--:--' 'T3 invalid preview'
    Assert-Contains $t '请输入有效时长（小时 0–23，分钟 0–59）' 'T3 validation message'
    $en = Get-ButtonEnabled '开始倒计时'
    Assert-True (-not $en) 'T3 start button disabled when invalid'
    Focus-WidgetButton '关闭'
    Start-Sleep -Milliseconds 250
    Shot '08-validation-error.png' 'card'

    # prepare 2-minute plan
    Invoke-Btn '预设 30 分钟'
    Start-Sleep -Milliseconds 300
    Set-WidgetEdit '小时' '0'
    Start-Sleep -Milliseconds 300
    Set-WidgetEdit '分钟' '02'
    Start-Sleep -Milliseconds 450
    Focus-WidgetButton '开始倒计时'
    Start-Sleep -Milliseconds 200
    $t = Texts; Log ("  prepared 2min: " + $t)
    Assert-Contains $t '00:02:00' 'T4 prepared duration'

    # ---------- U1 tactile feedback ----------
    Log "[U1] Tactile feedback: rest / hover / pressed states with real mouse"
    $rU = Get-Rect
    $primaryX = $rU.Left + 315; $primaryY = $rU.Top + 592
    $presetX = $rU.Left + 201; $presetY = $rU.Top + 354
    $pinX = $rU.Left + 441; $pinY = $rU.Top + 91
    Log ("  button points: primary=(" + $primaryX + "," + $primaryY + ") preset15=(" + $presetX + "," + $presetY + ") pin=(" + $pinX + "," + $pinY + ")")
    Mouse @('move', '1200', '1200')
    Start-Sleep -Milliseconds 450
    Shot '09-tactile-rest.png' 'card'
    Hover-At $primaryX $primaryY
    Start-Sleep -Milliseconds 450
    Shot '10-tactile-hover-primary.png' 'card'
    Log "  press and hold primary '开始倒计时' (release outside cancels click)"
    Down-At $primaryX $primaryY
    Start-Sleep -Milliseconds 300
    Shot '11-tactile-pressed-primary.png' 'card'
    Up-At 1200 1200
    Start-Sleep -Milliseconds 550
    Assert-Contains (Texts) '待设定' 'U1 releasing primary outside cancels the click (still idle)'
    Log "  press and hold preset '15 分钟' (release outside cancels click)"
    Down-At $presetX $presetY
    Start-Sleep -Milliseconds 300
    Shot '12-tactile-pressed-preset.png' 'card'
    Up-At 1200 1200
    Start-Sleep -Milliseconds 550
    Assert-Contains (Texts) '00:02:00' 'U1 preset press released outside leaves preview unchanged (00:02:00)'
    Log "  press and hold pin icon (release outside cancels toggle)"
    Down-At $pinX $pinY
    Start-Sleep -Milliseconds 300
    Shot '13-tactile-pressed-pin.png' 'card'
    Up-At 1200 1200
    Start-Sleep -Milliseconds 550
    Assert-Contains (Read-Settings) '"Topmost": true' 'U1 pin press released outside does not toggle topmost'

    # ---------- T4 real countdown + overlay + continue + cancel ----------
    Log "[T4] Real countdown 2-minute plan + close-confirm overlay + continue + cancel"
    $t = Texts; Assert-Contains $t '00:02:00' 'T4 duration still prepared'
    $startAt = Get-Date
    Log ("  start wall time: " + $startAt.ToString('HH:mm:ss.fff'))
    $lc = LogCount
    Invoke-Btn '开始倒计时'
    Start-Sleep -Milliseconds 1800
    Log "  dismiss Windows shutdown notice via its own '关闭' button (plan stays active)"
    $noticeOut = & python (Join-Path $root 'tools\dismiss-notice.py') 5
    $noticeOut | ForEach-Object { Log ("  notice: " + $_) }
    Assert-True ($LASTEXITCODE -eq 0) 'T4 Windows notice dismissed (screen bright)'
    Start-Sleep -Milliseconds 400
    $t = Texts; Log ("  [+" + [int]((Get-Date) - $startAt).TotalSeconds + "s @ " + (Get-Date).ToString('HH:mm:ss') + "] " + $t)
    Assert-Contains $t '关机倒计时中' 'T4 running status'
    Assert-Contains $t '2 分钟计划' 'T4 plan tag'
    Assert-Contains $t '关闭小组件会先确认并取消计划' 'T4 footer hint'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'exec: shutdown.exe /s /t 120' 'T4 app scheduled a 2-minute plan'
    Assert-NotContains $nl '/f' 'T4 scheduled command has no /f flag'
    Assert-Contains $nl 'exit=0' 'T4 shutdown /s exit=0'
    Assert-Contains $nl 'state=Running' 'T4 state=Running'
    Shot '14-running-early.png' 'card'

    Log "[F5] Minimize while counting down -> mini active scene + progress ring"
    $lc = LogCount
    Invoke-Btn '最小化'
    Start-Sleep -Milliseconds 1100
    $rm = Get-Rect
    Log ("  mini rect: " + (Format-Rect $rm))
    Assert-Near $rm.Width 192 2 'F5 mini width while running'
    Assert-Near $rm.Height 192 2 'F5 mini height while running'
    $b0 = Buttons; Log ("  mini buttons: " + $b0)
    Assert-Contains $b0 '定时关机 · 倒计时 ' 'F5 mini tooltip shows countdown'
    Assert-Contains $b0 '点击展开' 'F5 mini tooltip hint'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mini scene=Active' 'F5 mini scene switched to Active'
    Assert-Contains $nl 'mode=mini' 'F5 app log mode=mini'
    Shot '15-mini-active-t0.png' 'window'
    Start-Sleep -Milliseconds 1250
    Shot '16-mini-active-t1.png' 'window'
    $b1 = Buttons; Log ("  mini buttons later: " + $b1)
    Assert-True ($b0 -ne $b1) 'F5 mini tooltip countdown updates over time'
    $pd = PixDiff '15-mini-active-t0.png' '16-mini-active-t1.png' 86 20
    Assert-True ($pd.Changed -ge 300) ("F6 active scene animates inside the circle: changed_pixels=" + $pd.Changed + " (>= 300)")

    Log "  expand from mini via UIA Invoke of the mini button during countdown"
    $lc = LogCount
    Invoke-MiniButton
    Start-Sleep -Milliseconds 850
    $re = Get-Rect
    Log ("  expanded rect: " + (Format-Rect $re))
    Assert-Near $re.Width 630 2 'F5 expanded again during countdown'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=expanded' 'F5 expanded via mini click logged'
    $t = Texts; Log ("  running texts after re-expand: " + $t)
    Assert-Contains $t '关机倒计时中' 'T4 still running after expand'
    $remain = 32000 - [int]((Get-Date) - $startAt).TotalMilliseconds
    if ($remain -gt 0) { Start-Sleep -Milliseconds $remain }
    $t = Texts; Log ("  [+" + [int]((Get-Date) - $startAt).TotalSeconds + "s @ " + (Get-Date).ToString('HH:mm:ss') + "] " + $t)
    Assert-Contains $t '关机倒计时中' 'T4 still running at +32s'
    Shot '17-running-32s.png' 'card'
    Invoke-Btn '关闭'
    Start-Sleep -Milliseconds 700
    $t = Texts; $b = Buttons
    Log ("  overlay texts: " + $t)
    Log ("  overlay buttons: " + $b)
    Assert-Contains $t '要取消关机并关闭吗？' 'T4 close confirm title'
    Assert-Contains $b '继续倒计时' 'T4 keep-running button'
    Assert-Contains $b '取消关机并退出' 'T4 confirm-close button'
    Shot '18-close-confirm.png' 'card'
    Invoke-Btn '继续倒计时'
    Start-Sleep -Milliseconds 700
    $b = Buttons; $t = Texts
    Log ("  after keep-running buttons: " + $b)
    Assert-NotContains $b '继续倒计时' 'T4 overlay closed after keep-running'
    Assert-Contains $t '关机倒计时中' 'T4 countdown still active after keep-running'
    $lc = LogCount
    Invoke-Btn '取消关机'
    Start-Sleep -Milliseconds 1300
    $t = Texts; Log ("  after cancel texts: " + $t)
    Assert-Contains $t '距离关机' 'T4 idle view restored'
    Assert-Contains $t '00:02:00' 'T4 preview restored'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'exec: shutdown.exe /a' 'T4 app cancelled via shutdown /a'
    Assert-Contains $nl 'exit=0' 'T4 cancel exit=0'
    Assert-Contains $nl 'state=Idle' 'T4 returned to Idle'
    $code = ExternalAbort
    Log ("  external shutdown.exe /a after UI cancel: exit=" + $code + " (expect 1116)")
    Assert-True ($code -eq 1116) 'T4 no OS shutdown plan remains (exit 1116)'

    Log "[F5b] Minimize after cancel -> mini idle scene restored"
    $lc = LogCount
    Invoke-Btn '最小化'
    Start-Sleep -Milliseconds 1000
    $b = Buttons; Log ("  mini buttons: " + $b)
    Assert-Contains $b '定时关机 · 待设定 · 点击展开' 'F5b mini tooltip back to idle'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mini scene=Idle' 'F5b mini scene switched back to Idle'
    Shot '19-mini-idle-after-cancel.png' 'window'

    Log "[U1-mini] Press and hold mini circle (tactile), release inside to expand"
    $rm = Get-Rect
    $mcx = [int](($rm.Left + $rm.Right) / 2); $mcy = [int](($rm.Top + $rm.Bottom) / 2)
    Hover-At $mcx $mcy
    Start-Sleep -Milliseconds 400
    Down-At $mcx $mcy
    Start-Sleep -Milliseconds 300
    Shot '20-tactile-pressed-mini.png' 'window'
    Log "  release at the same point -> click expands"
    $lc = LogCount
    Up-At $mcx $mcy
    Start-Sleep -Milliseconds 950
    $re = Get-Rect
    Log ("  expanded rect: " + (Format-Rect $re))
    Assert-Near $re.Width 630 2 'U1 mini press-release expands widget'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=expanded' 'U1 expand after mini press logged'

    # ---------- T5 external cancel then app cancel (1116 tolerance) ----------
    Log "[T5] External cancel then app cancel (exit 1116 tolerated)"
    $t = Texts
    Assert-Contains $t '00:02:00' 'T5 duration ready'
    $lc = LogCount
    Invoke-Btn '开始倒计时'
    Start-Sleep -Milliseconds 1500
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'exec: shutdown.exe /s /t 120' 'T5 plan scheduled'
    $code = ExternalAbort
    Log ("  external shutdown.exe /a while running: exit=" + $code + " (expect 0 = plan existed in Windows)")
    Assert-True ($code -eq 0) 'T5 Windows had an active shutdown plan'
    Start-Sleep -Milliseconds 500
    $t = Texts
    Assert-Contains $t '关机倒计时中' 'T5 app still in running view before cancel'
    $lc = LogCount
    Invoke-Btn '取消关机'
    Start-Sleep -Milliseconds 1300
    $t = Texts; Log ("  after cancel texts: " + $t)
    Assert-Contains $t '距离关机' 'T5 idle view restored when OS had no plan'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'exec: shutdown.exe /a' 'T5 app attempted shutdown /a'
    Assert-Contains $nl 'exit=1116' 'T5 app log records shutdown /a exit=1116'
    Assert-Contains $nl 'state=Idle' 'T5 app returned to Idle'
    Assert-NotContains $t '失败' 'T5 no error text shown to user'
    Shot '21-after-external-cancel.png' 'card'
    $code = ExternalAbort
    Log ("  external shutdown.exe /a after recovery: exit=" + $code + " (expect 1116)")
    Assert-True ($code -eq 1116) 'T5 no OS plan remains'

    # ---------- T6 close while running -> hide to tray; tray exit -> confirm -> cancel & exit ----------
    Log "[T6] Close while running -> hides to tray; tray exit asks to cancel and exit"
    $lc = LogCount
    Invoke-Btn '开始倒计时'
    Start-Sleep -Milliseconds 1400
    Assert-Contains (Texts) '关机倒计时中' 'T6 countdown running before close'
    Invoke-Btn '关闭'
    Start-Sleep -Milliseconds 900
    $cnt = WidgetProcessCount
    Log ("  process count after close while running: " + $cnt + " visible=" + (Test-WidgetVisible))
    Assert-True ($cnt -eq 1) 'T6 close while running keeps the process alive in tray'
    Assert-True (-not (Test-WidgetVisible)) 'T6 window hidden to tray'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=tray-hidden' 'T6 hide logged'
    Assert-Contains $nl 'tray hint shown' 'E1 first hide shows the tray balloon hint once'
    Assert-NotContains $nl 'exec: shutdown.exe /a' 'T6 close while running did not cancel the plan'
    Shot '24-tray-hint-balloon.png' 'full'
    Start-Sleep -Milliseconds 3800
    Log "  tray menu exit while hidden+running -> reveals widget with confirm overlay"
    $lc = LogCount
    Tray 'exit'
    Start-Sleep -Milliseconds 900
    Assert-True (Test-WidgetVisible) 'T6 tray exit reveals the widget'
    $b = Buttons; $t = Texts
    Log ("  after tray exit buttons: " + $b)
    Log ("  after tray exit texts: " + $t)
    Assert-Contains $b '继续倒计时' 'T6 tray exit while running shows keep-running button'
    Assert-Contains $b '取消关机并退出' 'T6 tray exit while running shows confirm exit button'
    Assert-Contains $t '要取消关机并关闭吗？' 'T6 confirm overlay title'
    Shot '25-tray-exit-confirm-running.png' 'card'
    Log "  keep-running closes the overlay and resumes the countdown"
    Invoke-Btn '继续倒计时'
    Start-Sleep -Milliseconds 700
    $b = Buttons; $t = Texts
    Assert-NotContains $b '继续倒计时' 'T6 overlay dismissed by keep-running'
    Assert-Contains $t '关机倒计时中' 'T6 countdown continues after keep-running'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=tray-shown' 'T6 tray exit reveal logged'
    Log "  tray exit again -> confirm cancel and exit"
    $lc = LogCount
    Tray 'exit'
    Start-Sleep -Milliseconds 800
    Assert-Contains (Buttons) '取消关机并退出' 'T6 overlay present again'
    Invoke-Btn '取消关机并退出'
    Start-Sleep -Milliseconds 2200
    $cnt = WidgetProcessCount
    Log ("  process count after confirm exit: " + $cnt)
    Assert-True ($cnt -eq 0) 'T6 app exited after cancelling plan'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'exec: shutdown.exe /a' 'T6 cancel command executed'
    Assert-Contains $nl 'app closed' 'T6 app closed log'
    $code = ExternalAbort
    Log ("  external shutdown.exe /a after app exit: exit=" + $code + " (expect 1116)")
    Assert-True ($code -eq 1116) 'T6 no OS plan remains after app exit'
    Log ("  settings.json: " + (Compress-Json (Read-Settings)))

    # ---------- T7 relaunch: mini persisted, single instance, pin, drag, close ----------
    Log "[T7] Relaunch: starts mini at persisted anchor; second launch expands; pin; drag; close"
    $miniBefore = $r4
    Log ("  expected mini rect from F4 drag: " + (Format-Rect $miniBefore))
    $lc = LogCount
    Start-Process -FilePath $exe | Out-Null
    Wait-Widget 15
    Start-Sleep -Milliseconds 1400
    $p = Get-WidgetProcess
    Log ("  relaunched pid=" + $p.Id + " path=" + $p.Path)
    Mouse @('move', '1200', '1200')
    Start-Sleep -Milliseconds 250
    $rr = Get-Rect
    Log ("  relaunch rect: " + (Format-Rect $rr))
    Assert-Near $rr.Width 192 2 'T7 relaunch default mode is mini'
    Assert-Near $rr.Height 192 2 'T7 relaunch default mode is mini (height)'
    Assert-Near $rr.Left $miniBefore.Left 4 'T7 mini restored at persisted left'
    Assert-Near $rr.Top $miniBefore.Top 4 'T7 mini restored at persisted top'
    $b = Buttons
    Assert-Contains $b '定时关机 · 待设定 · 点击展开' 'T7 relaunch mini idle tooltip'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=mini' 'T7 relaunch logs mode=mini'
    Shot '22-relaunch-mini-persisted.png' 'window'

    Log "  second instance: process count stays 1 and existing mini expands"
    $lc = LogCount
    $hotSw = [System.Diagnostics.Stopwatch]::StartNew()
    Start-Process -FilePath $exe | Out-Null
    $hotMs = -1
    while ($hotSw.ElapsedMilliseconds -lt 5000) {
        try {
            $probeRect = Get-Rect
            if ($probeRect.Width -ge 620) { $hotMs = $hotSw.ElapsedMilliseconds; break }
        } catch { }
        Start-Sleep -Milliseconds 20
    }
    Log ("  hot_start_second_launch_to_expanded_ms=" + $hotMs + " (poll via rect.py, includes second process launch)")
    Start-Sleep -Milliseconds 300
    $cnt = WidgetProcessCount
    Log ("  process count after launching second instance: " + $cnt)
    Assert-True ($cnt -eq 1) 'T7 single instance (second launch exited)'
    $rs = Get-Rect
    Log ("  rect after second launch: " + (Format-Rect $rs))
    Assert-True ($hotMs -ge 0) 'T7 second launch expands existing widget'
    Assert-Near $rs.Width 630 2 'T7 second launch expands existing widget'
    Assert-Near $rs.Height 810 2 'T7 second launch expands existing widget (height)'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=expanded' 'T7 second launch delivered show request'
    $t = Texts; Log ("  texts: " + $t)
    Assert-Contains $t '00:30:00' 'T7 state resets to default idle preview'
    Assert-Contains $t '待设定' 'T7 idle state after relaunch'

    Log "  pin toggle off/on"
    Invoke-Btn '置顶开关'
    Start-Sleep -Milliseconds 550
    $s = Read-Settings
    Log ("  settings.json after unpin: " + (Compress-Json $s))
    Assert-Contains $s '"Topmost": false' 'T7 pin off saved to settings'
    Shot '23-pin-unpinned.png' 'card'
    Invoke-Btn '置顶开关'
    Start-Sleep -Milliseconds 550
    $s = Read-Settings
    Assert-Contains $s '"Topmost": true' 'T7 pin on saved to settings'

    Log "[T7-drag] Drag expanded window by blank header with real mouse (dx=-100, dy=+70)"
    $dragOk = $false
    for ($attempt = 1; $attempt -le 3 -and -not $dragOk; $attempt++) {
        $posOut = Get-Rect
        $sx = $posOut.Left + 330; $sy = $posOut.Top + 100
        $ex = $sx - 100; $ey = $sy + 70
        Log ("  attempt " + $attempt + " drag header (" + $sx + "," + $sy + ") -> (" + $ex + "," + $ey + "); rect=" + (Format-Rect $posOut))
        Drag-Mouse $sx $sy $ex $ey
        Start-Sleep -Milliseconds 300
        $rr = Get-Rect
        $dx = $rr.Left - $posOut.Left; $dy = $rr.Top - $posOut.Top
        Log ("  dragged rect: " + (Format-Rect $rr) + " delta=(" + $dx + "," + $dy + ")")
        if ([Math]::Abs($dx + 100) -le 10 -and [Math]::Abs($dy - 70) -le 10) { $dragOk = $true }
        if (-not $dragOk) { Log "  attempt did not move the window as expected; retrying" }
    }
    Assert-True $dragOk 'T7 drag moved expanded window by (-100, +70) within tolerance'
    $rDrag = Get-Rect

    Log "  idle close (X) -> hides to tray, persists position, process stays"
    $lc = LogCount
    Invoke-Btn '关闭'
    Start-Sleep -Milliseconds 900
    $cnt = WidgetProcessCount
    Log ("  process count after idle close: " + $cnt + " visible=" + (Test-WidgetVisible))
    Assert-True ($cnt -eq 1) 'T7 idle close keeps the process alive in tray'
    Assert-True (-not (Test-WidgetVisible)) 'T7 window hidden after idle close'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=tray-hidden' 'T7 idle close logged hide to tray'
    Assert-NotContains $nl 'app closed' 'T7 idle close did not exit'
    $s = Read-Settings
    Log ("  settings.json after hide: " + (Compress-Json $s))
    $sLeft = Get-SettingNumber $s 'Left'; $sTop = Get-SettingNumber $s 'Top'
    Assert-Near $sLeft ($rDrag.Left / 1.5) 1.2 'T7 hide persisted dragged Left'
    Assert-Near $sTop ($rDrag.Top / 1.5) 1.2 'T7 hide persisted dragged Top'
    Assert-Contains $s '"TrayHintShown": true' 'T7 tray hint not repeated on later hides'
    Log "  tray show -> widget visible again with idle view"
    $lc = LogCount
    Tray 'show'
    Start-Sleep -Milliseconds 900
    Assert-True (Test-WidgetVisible) 'E3 tray show makes the widget visible again'
    $t = Texts; Log ("  after tray show texts: " + $t)
    Assert-Contains $t '待设定' 'T7 tray show restores the expanded idle view'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'mode=tray-shown' 'T7 tray show logged'
    Shot '26-tray-shown-idle.png' 'card'
    Log "  tray exit (idle) -> process exits"
    $lc = LogCount
    Tray 'exit'
    Start-Sleep -Milliseconds 2000
    $cnt = WidgetProcessCount
    Log ("  process count after tray exit: " + $cnt)
    Assert-True ($cnt -eq 0) 'E4 tray exit while idle exits the process'
    $nl = NewLog $lc
    Log ("  new app.log: " + ($nl -replace "`r?`n", ' || '))
    Assert-Contains $nl 'app closed' 'T7 tray exit logged app closed'
    $s = Read-Settings
    Log ("  settings.json final: " + (Compress-Json $s))
    $sLeft = Get-SettingNumber $s 'Left'; $sTop = Get-SettingNumber $s 'Top'
    Assert-Near $sLeft ($rDrag.Left / 1.5) 1.2 'T7 final position Left ~ dragged window left'
    Assert-Near $sTop ($rDrag.Top / 1.5) 1.2 'T7 final position Top ~ dragged window top'
    Assert-Contains $s '"Topmost": true' 'T7 topmost saved true'

    Copy-Item -LiteralPath $logFile -Destination (Join-Path $acc 'app-log.txt') -Force
    Copy-Item -LiteralPath $settingsFile -Destination (Join-Path $acc 'settings-final.json') -Force
    Log "[DONE] All acceptance steps passed."
}
catch {
    Log ("[ERROR] " + $_.Exception.Message)
    Log ("  at: " + $_.InvocationInfo.PositionMessage)
    throw
}
finally {
    try {
        if ((WidgetProcessCount) -gt 0) {
            Log "[CLEANUP] widget still running; trying UI cancel / close"
            try {
                $b = Buttons
                $parts = @($b -split ' \| ' | Where-Object { $_ })
                if ($parts.Count -eq 1 -and $b.IndexOf('定时关机 ·', [System.StringComparison]::Ordinal) -ge 0) {
                    Log "  cleanup: widget is in mini mode; expanding via UIA Invoke"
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
                        try {
                            Invoke-WidgetButton '取消关机'
                            Log "  cleanup: cancelled via UI"
                            Start-Sleep -Milliseconds 1200
                        } catch {
                            Log ("  cleanup cancel failed: " + $_.Exception.Message)
                        }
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
