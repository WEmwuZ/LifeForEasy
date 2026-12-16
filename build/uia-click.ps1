param(
    [Parameter(Mandatory = $true)][string]$Name,
    [string]$ControlType = ''
)

# 简易 UIA 点击工具：按名称查找元素并 Invoke。
# 用途：本机自测时驱动 WinUI 界面切换页面，避免手工点击。
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process -Name 'LifeForEasy.App.WinUI' -ErrorAction Stop | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::NameProperty, $Name)

$elements = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
"匹配到 $($elements.Count) 个元素: $Name"

foreach ($el in $elements) {
    $type = $el.Current.ControlType.ProgrammaticName
    "  - $type"

    if ($ControlType -and $type -ne "ControlType.$ControlType") { continue }

    $pattern = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
        "    已 Invoke"
        return
    }

    if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) {
        $pattern.Select()
        "    已 Select"
        return
    }

    if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
        $pattern.Toggle()
        "    已 Toggle"
        return
    }
}

"未找到可操作元素"
