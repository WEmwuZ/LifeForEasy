param(
    [int]$X = 800,
    [int]$Y = 500,
    [int]$Notches = -5
)

# 在指定坐标滚动鼠标滚轮（负值向下），用于查看页面下半部分。
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class MouseWheel {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    public const uint WHEEL = 0x0800;
    public static void Scroll(int x, int y, int notches) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(120);
        mouse_event(WHEEL, 0, 0, (uint)(notches * 120), UIntPtr.Zero);
    }
}
"@

[MouseWheel]::Scroll($X, $Y, $Notches)
"已在 ($X, $Y) 滚动 $Notches 格"
