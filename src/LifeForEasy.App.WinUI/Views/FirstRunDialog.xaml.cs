using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 首次启动的欢迎弹窗。
///
/// 设计要点：
///   1. 只有第一次打开软件时主动弹出，不是独立页面也不是模块；
///   2. 右上角有 Skip，点了就完全跳过初始化，之后不再自动出现；
///   3. 「让我们开始」只是结束弹窗，后续进入 HWINFO 与兴趣选择流程，
///      不在这里直接改系统。
/// </summary>
public sealed partial class FirstRunDialog : ContentDialog
{
    public FirstRunDialog()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>用户是否点了右上角 Skip。</summary>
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

    /// <summary>
    /// Windows 11 风格圆角。ContentDialog 的默认模板背景容器在非打包运行下
    /// 不一定带圆角，加载后从自身视觉树里找到承载背景的 Border，设为 8px 圆角。
    /// 只从对话框自身向下找，避免改到窗口根容器。
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyWin11Corner(this, 0);
    }

    private static void ApplyWin11Corner(DependencyObject node, int depth)
    {
        if (depth > 8)
        {
            return;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);

            if (child is Border border
                && border.Background is not null
                && border.CornerRadius == default)
            {
                border.CornerRadius = new CornerRadius(8);
            }

            ApplyWin11Corner(child, depth + 1);
        }
    }
}
