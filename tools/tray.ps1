param([string]$Action = 'show')
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$root = [System.Windows.Automation.AutomationElement]::RootElement
$python = 'python'
$mouse = Join-Path $PSScriptRoot 'mouse.py'

function Get-TopWindows {
    return $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
}

function Get-OverflowWindow {
    foreach ($w in (Get-TopWindows)) {
        if ($w.Current.ClassName -eq 'TopLevelWindowForOverflowXamlIsland') { return $w }
    }
    return $null
}

function Get-Center($el) {
    $r = $el.Current.BoundingRectangle
    if ($r.Width -le 0 -or $r.Height -le 0) { throw "element has empty rect" }
    return @([int]($r.Left + $r.Width / 2), [int]($r.Top + $r.Height / 2))
}

function Invoke-Mouse([string]$cmd, [int]$x, [int]$y) {
    $out = & $python $mouse $cmd $x $y 2>&1
    if ($LASTEXITCODE -ne 0) { throw ("mouse.py failed: " + ($out -join ' ')) }
    return ($out -join ' ')
}

function Ensure-OverflowOpen {
    $ov = Get-OverflowWindow
    if ($ov) { return $ov }
    $tray = $null
    foreach ($w in (Get-TopWindows)) {
        if ($w.Current.ClassName -eq 'Shell_TrayWnd') { $tray = $w; break }
    }
    if (-not $tray) { throw "taskbar window not found" }
    $overflowBtn = $null
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    foreach ($b in $tray.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
        if ($b.Current.Name -like '显示隐藏的图标*' -or $b.Current.Name -like 'Show hidden icons*') { $overflowBtn = $b; break }
    }
    if (-not $overflowBtn) { throw "overflow chevron button not found" }
    $c = Get-Center $overflowBtn
    $null = Invoke-Mouse 'click' $c[0] $c[1]
    Start-Sleep -Milliseconds 800
    $ov = Get-OverflowWindow
    if (-not $ov) { throw "overflow flyout did not open" }
    return $ov
}

function Find-TrayIcon {
    $ov = Ensure-OverflowOpen
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    foreach ($b in $ov.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
        if ($b.Current.Name -like '定时关机*') { return $b }
    }
    return $null
}

function Find-MenuItem([string]$name, [int]$timeoutMs = 2500) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        foreach ($w in (Get-TopWindows)) {
            $cls = $w.Current.ClassName
            if ($cls -like 'WindowsForms10.Window*' -or $cls -eq '#32768') {
                $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
                $items = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
                foreach ($it in $items) {
                    if ($it.Current.ControlType.ProgrammaticName -eq 'ControlType.MenuItem') { return $it }
                }
            }
        }
        Start-Sleep -Milliseconds 80
    }
    return $null
}

try {
    if ($Action -eq 'probe') {
        $ov = Get-OverflowWindow
        if ($ov) {
            $all = $ov.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($e in $all) {
                if ($e.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
                    Write-Output ("overflow button: [" + $e.Current.Name + "] rect=" + $e.Current.BoundingRectangle)
                }
            }
        }
        else { Write-Output "overflow window closed" }
        exit 0
    }

    if ($Action -notin @('show', 'exit')) { throw "usage: tray.ps1 -Action show|exit|probe" }
    $itemName = if ($Action -eq 'exit') { '退出' } else { '显示小组件' }

    $icon = Find-TrayIcon
    if (-not $icon) { throw "tray icon not found in overflow area" }
    $ic = Get-Center $icon
    Write-Output ("tray icon: [" + $icon.Current.Name + "] center=(" + $ic[0] + "," + $ic[1] + ")")
    $null = Invoke-Mouse 'rightclick' $ic[0] $ic[1]
    $item = Find-MenuItem $itemName
    if (-not $item) { throw "tray menu item not found: $itemName" }
    # Pull the cursor off the tray icon: Windows 11 keeps its XAML icon tooltip popup above the WinForms menu for a
    # few seconds, and that popup swallows clicks aimed at the item center. Then verify the hit-test before clicking.
    $null = Invoke-Mouse 'move' 640 400
    $ir = $item.Current.BoundingRectangle
    $candidates = @(
        @([int]($ir.Left + $ir.Width / 2), [int]($ir.Top + $ir.Height / 2)),
        @([int]($ir.Left + 24), [int]($ir.Top + $ir.Height / 2))
    )
    $mc = $null
    $hitLog = ''
    foreach ($pt in $candidates) {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        while ($sw.ElapsedMilliseconds -lt 2500) {
            $o = & $python (Join-Path $PSScriptRoot 'whois.py') 'hit' $pt[0] $pt[1] 'WindowsForms10' '#32768' 2>&1
            if ($LASTEXITCODE -eq 0) { $mc = $pt; break }
            $hitLog = ($o -join ' ')
            Start-Sleep -Milliseconds 120
        }
        if ($mc) { break }
    }
    if (-not $mc) { throw ("menu item is covered by another window: " + $hitLog) }
    Write-Output ("menu item: [" + $item.Current.Name + "] click=(" + $mc[0] + "," + $mc[1] + ")")
    $null = Invoke-Mouse 'click' $mc[0] $mc[1]
    Start-Sleep -Milliseconds 400
    exit 0
}
catch {
    [Console]::Error.WriteLine("tray action failed: " + $_.Exception.Message)
    exit 1
}
