Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

# 列出全部 ToggleSwitch 的屏幕坐标（物理像素），供坐标点击使用。
$proc = Get-Process -Name 'LifeForEasy.App.WinUI' -ErrorAction Stop | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Button)

$all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
foreach ($el in $all) {
    $r = $el.Current.BoundingRectangle
    if ($r.Width -le 0) { continue }
    $isToggle = $el.Current.Name -in @('已启用', '已关闭')
    "{0,-10} {1,-8} x={2,7:F1} y={3,7:F1} w={4,4:F0} h={5,4:F0}" -f $el.Current.ControlType.ProgrammaticName.Replace('ControlType.', ''), $el.Current.Name, $r.X, $r.Y, $r.Width, $r.Height
}

"--- 屏幕 ---"
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Screen]::PrimaryScreen.Bounds
