using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 跳转原文的确认对话框。
/// 用户勾选"不再提醒"后，后续点击直接打开，不再弹此框。
/// </summary>
public sealed partial class OpenOriginalConfirmDialog : ContentDialog
{
    public OpenOriginalConfirmDialog()
    {
        InitializeComponent();
    }

    /// <summary>用户是否勾选了"不再提醒"。</summary>
    public bool SuppressNextTime => DontAskAgain.IsChecked == true;
}