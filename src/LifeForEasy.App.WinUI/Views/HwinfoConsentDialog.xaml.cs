using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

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
        Loaded += OnLoaded;
    }

    /// <summary>
    /// Win11 风格圆角。ContentDialog 的默认模板背景容器是直角矩形，
    /// 加载后从自身视觉树里找到承载背景的 Border，改成 8px 圆角。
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

            // ContentDialog 模板里承载圆角的 Border：背景非空、且当前无圆角。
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
