using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 优化项详细信息弹窗。磁贴布局点击磁贴后进入，
/// 展示实际操作内容与效果，并用标签显示分类与风险等级。
/// 主按钮「启用此优化」勾选该项；副按钮「返回」不改动。
/// 是否勾选由调用方 <see cref="OptimizePage"/> 根据 ShowAsync 结果处理。
/// </summary>
public sealed partial class TweakDetailDialog : ContentDialog
{
    public TweakDetailDialog(TweakOptionViewModel option)
    {
        InitializeComponent();
        Loaded += OnLoaded;

        TitleText.Text = option.Name;
        CategoryTag.Text = option.CategoryLabel;
        RiskTagText.Text = option.RiskLabel;

        // 非深度项用低强调背景，深度项保留警示底色。
        if (!option.IsDeep)
        {
            RiskTag.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["LfeSubtleBadgeBackgroundBrush"];
            RiskTagText.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["LfeTextTertiaryBrush"];
        }

        OperationText.Text = option.OperationText;
        EffectText.Text = option.EffectText;

        PrimaryButtonText = option.IsSelected ? "保持启用" : "启用此优化";
    }

    /// <summary>
    /// Windows 11 风格圆角。ContentDialog 的默认模板背景容器在非打包运行下
    /// 不一定带圆角，加载后从对话框自身视觉树向下找承载背景的 Border 与
    /// 圆角矩形背景层，统一设为 8px 圆角；只从对话框自身向下找，避免改到窗口根容器。
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyWin11Corner(this, 0);
    }

    private static void ApplyWin11Corner(DependencyObject node, int depth)
    {
        if (depth > 10)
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
            else if (child is Rectangle rectangle
                && rectangle.Fill is not null
                && rectangle.RadiusX == 0
                && rectangle.RadiusY == 0)
            {
                // 模板里的遮罩/背景层也可能用 Rectangle 绘制，统一圆角。
                rectangle.RadiusX = 8;
                rectangle.RadiusY = 8;
            }

            ApplyWin11Corner(child, depth + 1);
        }
    }
}
