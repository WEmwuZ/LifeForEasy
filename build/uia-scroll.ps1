param(
    [ValidateSet('Up', 'Down', 'Top', 'Bottom')][string]$Direction = 'Down',
    [double]$Percent = 100
)

# 用 UIA ScrollPattern 滚动主内容区（比鼠标滚轮可靠，不需要焦点与光标位置）。
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process -Name 'LifeForEasy.App.WinUI' -ErrorAction Stop | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty,
    $true)

$scrollables = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) |
    Where-Object { $_.Current.BoundingRectangle.Height -gt 200 })

"可滚动容器: $($scrollables.Count) 个"

foreach ($el in $scrollables) {
    $pattern = $null
    if (-not $el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$pattern)) {
        continue
    }

    if (-not $pattern.Current.VerticallyScrollable) {
        continue
    }

    switch ($Direction) {
        'Down'   { $pattern.SetScrollPercent(-1, [Math]::Min(100, $pattern.Current.VerticalScrollPercent + $Percent)) }
        'Up'     { $pattern.SetScrollPercent(-1, [Math]::Max(0, $pattern.Current.VerticalScrollPercent - $Percent)) }
        'Top'    { $pattern.SetScrollPercent(-1, 0) }
        'Bottom' { $pattern.SetScrollPercent(-1, 100) }
    }

    "已滚动: $($el.Current.ControlType.ProgrammaticName) → $($pattern.Current.VerticalScrollPercent)%"
}
