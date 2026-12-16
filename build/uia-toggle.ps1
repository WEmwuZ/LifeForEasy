param(
    # 按名称匹配，再用 Index 选第几个（0 起）。
    [string]$Name = '',
    [int]$Index = 0,
    # 只匹配 Y 坐标大于该值的元素，用于跳过上方同名开关。
    [double]$MinY = 0,
    [switch]$List
)

# 用 UIA Toggle 精确操作 ToggleSwitch。
# 为什么需要它：设置页有多个同名的「已启用/已关闭」开关，
# 按名字 Invoke 只会命中第一个，自测时需要能指定具体那一个。
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process -Name 'LifeForEasy.App.WinUI' -ErrorAction Stop | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Button)

$buttons = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) |
    Where-Object { $_.Current.BoundingRectangle.Width -gt 0 })

$toggles = @()
foreach ($el in $buttons) {
    $pattern = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
        $toggles += [pscustomobject]@{
            Element = $el
            Name = $el.Current.Name
            Y = $el.Current.BoundingRectangle.Y
            State = $pattern.Current.ToggleState
        }
    }
}

if ($List) {
    $i = 0
    foreach ($t in $toggles) {
        "[{0}] {1,-8} y={2,7:F0} {3}" -f $i, $t.Name, $t.Y, $t.State
        $i++
    }
    return
}

$candidates = $toggles
if ($Name) { $candidates = @($candidates | Where-Object { $_.Name -eq $Name }) }
if ($MinY -gt 0) { $candidates = @($candidates | Where-Object { $_.Y -gt $MinY }) }

if ($Index -ge $candidates.Count) {
    "候选只有 $($candidates.Count) 个，Index=$Index 越界"
    return
}

$target = $candidates[$Index]
$pattern = $null
$target.Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern) | Out-Null
$pattern.Toggle()
"已切换 [$Name] y=$([int]$target.Y)：$($target.State) → $($pattern.Current.ToggleState)"
