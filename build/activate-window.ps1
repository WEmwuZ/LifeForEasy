# 把主窗口切到前台。鼠标滚轮与坐标点击都需要窗口处于前台才生效。
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class WinActivate {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
    public static void Activate(IntPtr hwnd) {
        ShowWindow(hwnd, 9);   // SW_RESTORE
        SetForegroundWindow(hwnd);
    }
}
"@

$proc = Get-Process -Name 'LifeForEasy.App.WinUI' -ErrorAction Stop | Select-Object -First 1
[WinActivate]::Activate($proc.MainWindowHandle)
Start-Sleep -Milliseconds 300
"已激活: $($proc.MainWindowTitle)"
