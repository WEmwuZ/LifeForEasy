using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 首次启动的 HWINFO 许可弹窗。
/// 主按钮「允许」表示允许读取硬件信息；副按钮「不允许」表示禁止读取。
/// 结果由调用方根据 <see cref="ContentDialogResult"/> 判断：只有 Primary 才算允许。
/// </summary>
public sealed partial class HwinfoConsentDialog : ContentDialog
{
    public HwinfoConsentDialog()
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);
    }
}
