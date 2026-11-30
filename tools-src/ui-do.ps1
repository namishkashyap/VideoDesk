# Dev helper: drive TubeSaver through UI Automation, then take a screenshot.
#   ui-do.ps1 -Invoke "Download"      press a button by its accessible name
#   ui-do.ps1 -Tab "Metadata tab"     select a pane tab or option card (radio button)
#   ui-do.ps1 -SetUrl "https://..."   type into the link box (-Field "Video, channel or playlist link" for Study)
param([string]$Invoke = "", [string]$Tab = "", [string]$SetUrl = "", [string]$Field = "Video or playlist link", [int]$Wait = 2, [string]$Shot = "")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]
$proc = Get-Process VideoDesk -ErrorAction Stop | Select-Object -First 1
$root = $A::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children,
    (New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $proc.Id)))

function Find-ByName([string]$name, $type = $null) {
    $c = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)
    if ($type) { $c = New-Object System.Windows.Automation.AndCondition($c, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $type))) }
    $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
    if (-not $el) { throw "No element named '$name'" }
    return $el
}

if ($SetUrl) {
    $box = Find-ByName $Field
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($SetUrl)
}
if ($Tab) {
    (Find-ByName $Tab ([System.Windows.Automation.ControlType]::RadioButton)).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}
if ($Invoke) {
    $el = Find-ByName $Invoke ([System.Windows.Automation.ControlType]::Button)
    if (-not $el.Current.IsEnabled) { throw "'$Invoke' is disabled" }
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
Start-Sleep -Seconds $Wait
if ($Shot) { & (Join-Path $PSScriptRoot "shot.ps1") -Name $Shot }
