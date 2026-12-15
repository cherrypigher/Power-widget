param([string]$Action = 'probe')
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
foreach ($w in $wins) {
    $c = $w.Current
    $r = $c.BoundingRectangle
    if ($r.Top -gt 1000 -and $r.Width -gt 0) {
        Write-Output ("WIN class=" + $c.ClassName + " name=[" + $c.Name + "] rect=" + $r)
        $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($e in $all) {
            $ec = $e.Current
            if ($ec.Name -match '定时|关机' -or $ec.ControlType.ProgrammaticName -match 'MenuItem|ListItem|Button') {
                if ($ec.ControlType.ProgrammaticName -notmatch 'Button' -or $ec.Name -match '定时|关机') {
                    Write-Output ("  " + $ec.ControlType.ProgrammaticName + " name=[" + $ec.Name + "] rect=" + $ec.BoundingRectangle)
                }
            }
        }
    }
}
