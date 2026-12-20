using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 首次启动的欢迎弹窗。
///
/// 设计要点：
///   1. 只有第一次打开软件时主动弹出，不是独立页面也不是模块；
///   2. 右上角有「跳过初始化」，点了就完全跳过初始化，之后不再自动出现；
///   3. 「让我们开始」只是结束弹窗，后续进入 HWINFO 与兴趣选择流程，
///      不在这里直接改系统。
/// </summary>
public sealed partial class FirstRunDialog : ContentDialog
{
    public FirstRunDialog()
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);
    }

    /// <summary>用户是否点了右上角「跳过初始化」。</summary>
    public bool WasSkipped { get; private set; }

    private void OnSkipClick(object sender, RoutedEventArgs e)
    {
        WasSkipped = true;

        // Hide 会以 None 结果结束对话框，调用方据此判断"跳过"。
        Hide();
    }

    private void OnStartClick(object sender, RoutedEventArgs e)
    {
        // 调用方通过 WasSkipped 判断是否跳过，点击开始即正常结束。
        Hide();
    }

}
