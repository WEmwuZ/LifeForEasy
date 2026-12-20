using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 统一 ContentDialog 的 Win11 视觉：加载后在对话框自身视觉树中把承载背景的
/// Border / Rectangle 设为 8px 圆角，避免非打包默认模板出现直角弹窗。
/// 只遍历对话框自身，不触碰窗口根容器。
/// </summary>
internal static class Win11DialogChrome
{
    private const double CornerRadiusValue = 8;

    /// <summary>在对话框首次 Loaded（模板已套用）时应用统一圆角。每个对话框调用一次。</summary>
    public static void ApplyOnLoaded(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        dialog.Loaded -= OnDialogLoaded;
        dialog.Loaded += OnDialogLoaded;
    }

    private static void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is ContentDialog dialog)
        {
            Apply(dialog);
        }
    }

    private static void Apply(ContentDialog dialog)
    {
        ApplyNode(dialog, 0);
    }

    private static void ApplyNode(DependencyObject node, int depth)
    {
        if (depth > 16)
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
                border.CornerRadius = new CornerRadius(CornerRadiusValue);
            }
            else if (child is Rectangle rectangle
                && rectangle.Fill is not null
                && rectangle.RadiusX == 0
                && rectangle.RadiusY == 0)
            {
                // 模板可能用 Rectangle 绘制背景/遮罩层，一并圆角化。
                rectangle.RadiusX = CornerRadiusValue;
                rectangle.RadiusY = CornerRadiusValue;
            }

            ApplyNode(child, depth + 1);
        }
    }
}
