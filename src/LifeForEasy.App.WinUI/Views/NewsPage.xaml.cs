using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 科技资讯内嵌页。默认形态，非悬浮窗。
///
/// 点击条目直接打开对应新闻的原文链接，不再弹出新闻预览或跳转确认弹窗。
/// </summary>
public sealed partial class NewsPage : Page
{
    public NewsPage()
    {
        ViewModel = AppServices.Current.SharedNews;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>页面展示模型（与悬浮窗共享）。</summary>
    public NewsViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyDebugStatusVisibility();
    }

    /// <summary>底部操作调试文本默认隐藏，仅开发者开启“显示操作调试信息”后可见。</summary>
    public void ApplyDebugStatusVisibility()
    {
        DebugStatusText.Visibility = AppServices.Current.Preferences.DeveloperShowDebugStatus
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshAsync();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private void OnToggleFloatClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleFloating();

        if (App.Current is App app)
        {
            app.MainWindow?.SyncFloatingWindow();
        }
    }

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.AllowsItemClick)
        {
            return;
        }

        if (sender is not Button { Tag: NewsItemViewModel item })
        {
            return;
        }

        item.OpenOriginal();
    }
}
