Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Get-WidgetWindow {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $procs = Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -eq '定时关机' -or $_.ProcessName -eq 'ShutdownWidget' }
    foreach ($p in $procs) {
        $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)
        $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
        if ($wins.Count -ge 1) { return $wins[0] }
    }
    throw "Widget window not found"
}

function Get-WidgetProcess {
    $w = Get-WidgetWindow
    return Get-Process -Id $w.Current.ProcessId
}

function Find-WidgetElements([string]$name) {
    $w = Get-WidgetWindow
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Invoke-WidgetButton([string]$name) {
    $els = Find-WidgetElements $name
    foreach ($el in $els) {
        if ($el.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
            $p = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
            $p.Invoke()
            return
        }
    }
    throw "Button not found: $name"
}

function Set-WidgetEdit([string]$name, [string]$value) {
    $els = Find-WidgetElements $name
    foreach ($el in $els) {
        if ($el.Current.ControlType.ProgrammaticName -eq 'ControlType.Edit') {
            $p = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            $p.SetValue($value)
            return
        }
    }
    throw "Edit not found: $name"
}

function Get-WidgetTextValues {
    $w = Get-WidgetWindow
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    $els = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($el in $els) { $out.Add($el.Current.Name) }
    return $out
}

function Get-WidgetButtonNames {
    $w = Get-WidgetWindow
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $els = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($el in $els) { $out.Add($el.Current.Name) }
    return $out
}

function Focus-WidgetButton([string]$name) {
    $els = Find-WidgetElements $name
    foreach ($el in $els) {
        if ($el.Current.ControlType.ProgrammaticName -eq 'ControlType.Button') {
            $el.SetFocus()
            return
        }
    }
    throw "Button not found: $name"
}
