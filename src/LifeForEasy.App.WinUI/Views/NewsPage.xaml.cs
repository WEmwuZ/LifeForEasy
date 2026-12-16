using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 科技资讯内嵌页。默认形态，非悬浮窗。
///
/// 点击流程（按要求实现）：
///   点条目 → 应用内预览 → 点"前往原文" → 确认弹窗（是/否 + 不再提醒）
///   → 勾选"不再提醒"后，后续直接打开。
/// </summary>
public sealed partial class NewsPage : Page
{
    public NewsPage()
    {
        ViewModel = AppServices.Current.SharedNews;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>页面展示模型（与悬浮窗共享）。</summary>
    public NewsViewModel ViewModel { get; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PreviewRequested += OnPreviewRequested;
        await ViewModel.RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
        => ViewModel.PreviewRequested -= OnPreviewRequested;

    private async void OnPreviewRequested(object? sender, EventArgs e) => await ShowPreviewAsync();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private void OnToggleFloatClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleFloating();

        if (App.Current is App app)
        {
            app.MainWindow?.SyncFloatingWindow();
        }
    }

    private async void OnItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NewsItemViewModel item })
        {
            return;
        }

        ViewModel.Select(item.Item);
        await ShowPreviewAsync();
    }

    /// <summary>
    /// 显示预览，并在用户确认后打开原文。
    /// </summary>
    private async Task ShowPreviewAsync()
    {
        if (ViewModel.SelectedItem is not { } item)
        {
            return;
        }

        var preview = new NewsPreviewDialog(item) { XamlRoot = XamlRoot };
        AppServices.Current.Theme.ApplyTo(preview);
        var result = await preview.ShowAsync();

        if (result != ContentDialogResult.Primary)
        {
            ViewModel.ClearSelection();
            return;
        }

        // 点"前往原文"：按偏好决定是否再弹确认。
        if (ViewModel.ShouldConfirmExternalOpen)
        {
            var confirm = new OpenOriginalConfirmDialog { XamlRoot = XamlRoot };
            AppServices.Current.Theme.ApplyTo(confirm);
            var confirmed = await confirm.ShowAsync();

            if (confirmed != ContentDialogResult.Primary)
            {
                ViewModel.ClearSelection();
                return;
            }

            if (confirm.SuppressNextTime)
            {
                ViewModel.SuppressConfirmation();
            }
        }

        item.OpenOriginal();
        ViewModel.ClearSelection();
    }
}