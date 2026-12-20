using LifeForEasy.App.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 数据与隐私说明对话框。
///
/// 宽度处理说明：ContentDialog 的模板内部有一个限制宽度的容器
/// （ContentRoot / BackgroundElement），只设 MaxWidth 不起作用。
/// 必须在加载后从对话框内部向下找那个容器并放宽它的 MaxWidth。
///
/// 注意：只从 ContentDialog 自身向下遍历，不要从窗口根开始，
/// 否则会改到窗口的布局容器，导致对话框跑到左侧。
/// </summary>
public sealed partial class PrivacyDialog : ContentDialog
{
    public PrivacyDialog()
    {
        InitializeComponent();
        PrivacyPolicyLink.NavigateUri = new Uri(AppLinks.PrivacyPolicyUrl);
        ContactEmailLink.NavigateUri = new Uri(AppLinks.ContactEmailUri);
        Win11DialogChrome.ApplyOnLoaded(this);
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (XamlRoot?.Content is not FrameworkElement windowRoot)
        {
            return;
        }

        // 在窗口内容里找到本对话框元素，然后只从它向下放宽。
        var dialogRoot = FindDialog(windowRoot, 0);
        if (dialogRoot is null)
        {
            return;
        }

        Relax(dialogRoot, 0);
    }

    /// <summary>找到承载本对话框的元素。</summary>
    private ContentDialog? FindDialog(DependencyObject node, int depth)
    {
        if (depth > 8)
        {
            return null;
        }

        if (ReferenceEquals(node, this))
        {
            return this;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var found = FindDialog(VisualTreeHelper.GetChild(node, i), depth + 1);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>只放宽对话框内部的宽度容器。</summary>
    private static void Relax(DependencyObject node, int depth)
    {
        if (depth > 6)
        {
            return;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);

            if (child is FrameworkElement element && element.MaxWidth < 1000)
            {
                element.MaxWidth = double.PositiveInfinity;
            }

            Relax(child, depth + 1);
        }
    }
}
