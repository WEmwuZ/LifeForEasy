using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 硬件信息页首次打开的管理员许可确认弹窗。
/// 主按钮「允许」表示同意弹出 UAC 并以管理员权限读取硬件信息；
/// 副按钮「不允许」表示以有限模式仅读取普通权限可访问的硬件信息。
/// </summary>
public sealed partial class HardwareAdminConsentDialog : ContentDialog
{
    public HardwareAdminConsentDialog()
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);
    }
}
