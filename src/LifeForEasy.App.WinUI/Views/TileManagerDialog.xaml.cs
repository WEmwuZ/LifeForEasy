using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 「管理磁贴」二级界面。列出全部磁贴（含已隐藏与深度项），支持按名称/标签/喜好搜索筛选，
/// 喜好置顶；可逐项切换收藏与显示/隐藏。改动直接写入 UserPreferences 的
/// FavoriteTweaks / HiddenTweaks，优化功能页与设置页状态因此保持一致。
///
/// 尺寸策略沿用 ChangelogDialog（见其注释）：
///   - 不写固定宽高；按 XamlRoot.Size（DIP）计算 BackgroundElement 尺寸；
///   - 禁用模板外层 ContentScrollViewer 的滚动，标题 Auto、内容 * 行拿到剩余高度；
///   - 列表在自己的 ScrollViewer 内滚动，筛选区固定在顶部，不随列表滚走。
/// 与 ChangelogDialog 的区别：内容区不是单一滚动列表，而是「筛选区 + 列表」，
/// 因此只让列表所在的最后一行滚动。
/// </summary>
public sealed partial class TileManagerDialog : ContentDialog
{
    /// <summary>弹窗与窗口边缘的留白（DIP）。</summary>
    private const double EdgeMargin = 24;

    /// <summary>弹窗最大宽度（DIP）。</summary>
    private const double MaxDialogWidth = 760;

    /// <summary>弹窗最小宽度（DIP）。</summary>
    private const double MinDialogWidth = 420;

    /// <summary>弹窗最小可用高度（DIP）。</summary>
    private const double MinDialogHeight = 260;

    private XamlRoot? _xamlRoot;
    private Border? _backgroundElement;
    private ScrollViewer? _templateScroller;
    private bool _subscribed;

    public TileManagerDialog()
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);

        ViewModel = new TileManagerViewModel();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>管理列表的展示模型。</summary>
    public TileManagerViewModel ViewModel { get; }

    /// <summary>
    /// 用户关闭后（「完成」或 Esc 等关闭按钮）为 true，调用方据此刷新优化功能页与设置页状态。
    /// 每次切换收藏/隐藏都会立即落盘，关闭只是通知调用方刷新，不撤销任何已做切换。
    /// </summary>
    public bool StateChanged => ViewModel.HasChanges;

    /// <summary>主按钮「全部显示」：把全部隐藏磁贴恢复显示（不受当前筛选影响），喜好状态不变。</summary>
    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // 可能为 0：没有隐藏项时同样允许关闭，不写入任何偏好。
        ViewModel.ShowAllHidden();
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.SearchText = SearchBox.Text;
    }

    private void OnCategorySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ViewModel.CategoryId = CategoryBox.SelectedValue as string ?? string.Empty;
    }

    private void OnFavoritesOnlyClick(object sender, RoutedEventArgs e)
    {
        ViewModel.FavoritesOnly = FavoriteFilterButton.IsChecked == true;
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            ViewModel.ToggleFavorite(id);
        }
    }

    private void OnVisibilityClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            ViewModel.ToggleHidden(id);
        }
    }

    private void OnClearFiltersClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearFilters();
        SearchBox.Text = string.Empty;
        CategoryBox.SelectedIndex = 0;
        FavoriteFilterButton.IsChecked = false;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ResolveTemplateParts();
        SubscribeRoot();

        ApplyAdaptiveSize();
        DispatcherQueue.TryEnqueue(ApplyAdaptiveSize);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        UnsubscribeRoot();
    }

    private void SubscribeRoot()
    {
        var root = XamlRoot;
        if (_subscribed && ReferenceEquals(root, _xamlRoot))
        {
            return;
        }

        UnsubscribeRoot();
        _xamlRoot = root;
        if (_xamlRoot is not null)
        {
            _xamlRoot.Changed += OnXamlRootChanged;
            _subscribed = true;
        }
    }

    private void UnsubscribeRoot()
    {
        if (_subscribed && _xamlRoot is not null)
        {
            _xamlRoot.Changed -= OnXamlRootChanged;
        }

        _subscribed = false;
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        ApplyAdaptiveSize();
    }

    private void ResolveTemplateParts()
    {
        _backgroundElement ??= TryGetTemplateChild("BackgroundElement") as Border;
        _templateScroller ??= TryGetTemplateChild("ContentScrollViewer") as ScrollViewer;

        _backgroundElement ??= FindDescendant<Border>(this, "BackgroundElement");
        _templateScroller ??= FindDescendant<ScrollViewer>(this, "ContentScrollViewer");
    }

    private DependencyObject? TryGetTemplateChild(string name)
    {
        try
        {
            return GetTemplateChild(name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static T? FindDescendant<T>(DependencyObject root, string name)
        where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed && string.Equals(typed.Name, name, StringComparison.Ordinal))
            {
                return typed;
            }

            var found = FindDescendant<T>(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// 按窗口可用区域计算弹窗尺寸并应用到模板部件。
    /// 高度取可用高度减留白，与当前筛选结果数量无关，滚动时不会带动窗口尺寸。
    /// </summary>
    private void ApplyAdaptiveSize()
    {
        var root = _xamlRoot ?? XamlRoot;
        if (root is null)
        {
            return;
        }

        double availableWidth = root.Size.Width;
        double availableHeight = root.Size.Height;
        if (availableWidth <= 0 || availableHeight <= 0)
        {
            return;
        }

        var dialogWidth = Math.Clamp(availableWidth - EdgeMargin * 2, MinDialogWidth, MaxDialogWidth);
        dialogWidth = Math.Min(dialogWidth, Math.Max(1, availableWidth - 8));

        var dialogHeight = Math.Max(MinDialogHeight, availableHeight - EdgeMargin * 2);
        dialogHeight = Math.Min(dialogHeight, Math.Max(1, availableHeight - 8));

        if (_backgroundElement is null || _templateScroller is null)
        {
            ResolveTemplateParts();
        }

        MaxWidth = double.PositiveInfinity;
        MaxHeight = double.PositiveInfinity;
        MinWidth = 0;
        MinHeight = 0;

        if (_templateScroller is not null)
        {
            _templateScroller.VerticalScrollMode = ScrollMode.Disabled;
            _templateScroller.HorizontalScrollMode = ScrollMode.Disabled;
            _templateScroller.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _templateScroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _templateScroller.ZoomMode = ZoomMode.Disabled;
            _templateScroller.MaxHeight = double.PositiveInfinity;
            _templateScroller.VerticalAlignment = VerticalAlignment.Stretch;
            _templateScroller.HorizontalAlignment = HorizontalAlignment.Stretch;
        }

        if (_backgroundElement is Border background)
        {
            background.MaxWidth = double.PositiveInfinity;
            background.MaxHeight = double.PositiveInfinity;
            background.MinWidth = 0;
            background.MinHeight = 0;
            background.Width = dialogWidth;
            background.Height = dialogHeight;
            background.HorizontalAlignment = HorizontalAlignment.Center;
            background.VerticalAlignment = VerticalAlignment.Center;
        }

        RootGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
        RootGrid.VerticalAlignment = VerticalAlignment.Stretch;
        ListScrollViewer.VerticalAlignment = VerticalAlignment.Stretch;
    }
}
