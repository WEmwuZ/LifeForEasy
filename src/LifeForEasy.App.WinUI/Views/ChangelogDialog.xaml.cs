using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 更新历史对话框。按版本倒序展示新增与修复条目。
/// 默认只展示最近 <see cref="DefaultRecentVersionCount"/> 个版本；开发者开启
/// “显示完整更新公告”后展示全部版本（每次打开对话框时按当前偏好重新取数）。
///
/// 尺寸与滚动策略（曾出现两类问题，勿改回）：
///   1. 只设 MaxHeight 时，滚轮滚动会驱动对话框/窗口尺寸抖动；
///   2. 固定 Width/Height=680×460 时，默认模板的 BackgroundElement 带有
///      MaxWidth/MaxHeight 主题限制，且外层 ContentScrollViewer 会把超出部分裁掉，
///      导致标题、列表或底部按钮被截断。
///
/// 实际模板结构（WinUI generic.xaml DefaultContentDialogStyle，已核对）：
///   Border BackgroundElement（带 MaxWidth/MaxHeight，Center/Center）
///     Grid DialogSpace（行 * / Auto）
///       ScrollViewer ContentScrollViewer（内部 Grid 行 Auto / *：标题、内容）
///       Grid CommandSpace（底部按钮栏）
///
/// 现在的做法：
///   - BackgroundElement 的宽高按 XamlRoot.Size（逻辑像素 DIP，随窗口缩放与 DPI 自动变化）
///     计算：宽度 = 可用宽度减两侧留白并夹在 [MinDialogWidth, MaxDialogWidth]，
///     高度 = 可用高度减上下留白，不低于 MinDialogHeight；
///   - 解除 BackgroundElement 上的 MaxWidth/MaxHeight 主题上限后写入计算值；
///   - 外层 ContentScrollViewer 禁止滚动：内容 Grid 因而按视口高度排版，
///     标题行 Auto 完整显示、内容行 * 恰好得到剩余高度；
///   - 列表自己的 HistoryScrollViewer 占满内容行并在内部滚动，滚动条常驻并预留 20px；
///   - 尺寸只依赖窗口/DPI，与列表内容高度无关，滚动时不会发生任何尺寸变化。
/// </summary>
public sealed partial class ChangelogDialog : ContentDialog
{
    /// <summary>弹窗与窗口边缘的留白（DIP）。</summary>
    private const double EdgeMargin = 24;

    /// <summary>弹窗最大宽度（DIP）：宽窗口下不无限拉宽。</summary>
    private const double MaxDialogWidth = 760;

    /// <summary>弹窗最小宽度（DIP）。</summary>
    private const double MinDialogWidth = 360;

    /// <summary>弹窗最小可用高度（DIP）：窗口很矮时仍保证内部可滚动。</summary>
    private const double MinDialogHeight = 220;

    /// <summary>默认展示的最近版本数量。</summary>
    private const int DefaultRecentVersionCount = 5;

    private XamlRoot? _xamlRoot;
    private Border? _backgroundElement;
    private ScrollViewer? _templateScroller;
    private bool _subscribed;

    public ChangelogDialog()
    {
        InitializeComponent();
        Win11DialogChrome.ApplyOnLoaded(this);

        var preferences = AppServices.Current.Preferences;
        var allVersions = AppServices.Current.Content.Changelog.Versions;
        var shownVersions = preferences.DeveloperShowFullChangelog
            ? allVersions
            : allVersions.Take(DefaultRecentVersionCount);
        Versions = shownVersions
            .Select(v => new VersionEntryViewModel(v))
            .ToList();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>本次展示的版本（默认最近 5 个；开发者开启完整公告后为全部版本）。</summary>
    public IReadOnlyList<VersionEntryViewModel> Versions { get; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ResolveTemplateParts();
        SubscribeRoot();

        // 首次布局完成后再按窗口可用大小落一次尺寸；入队一次以覆盖模板套用后的初始布局。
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
        // 窗口大小或 DPI 变化：按新的 XamlRoot.Size 重算，不依赖内容高度。
        ApplyAdaptiveSize();
    }

    /// <summary>
    /// 找到模板里的 BackgroundElement 与 ContentScrollViewer。
    /// 只操作本对话框自身的模板部件，不触碰窗口根容器。
    /// </summary>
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
    /// XamlRoot.Size 单位是 DIP（逻辑像素），系统按当前 DPI 缩放渲染，这里不做手工乘除。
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

        // 可用区域减去留白。宽度夹在 [MinDialogWidth, MaxDialogWidth]；
        // 窗口过窄时再夹到窗口内，确保弹窗永远完整落在窗口里。
        var dialogWidth = Math.Clamp(availableWidth - EdgeMargin * 2, MinDialogWidth, MaxDialogWidth);
        dialogWidth = Math.Min(dialogWidth, Math.Max(1, availableWidth - 8));

        // 高度直接吃满可用高度减去留白：列表更高或更矮都不改变它。
        var dialogHeight = Math.Max(MinDialogHeight, availableHeight - EdgeMargin * 2);
        dialogHeight = Math.Min(dialogHeight, Math.Max(1, availableHeight - 8));

        if (_backgroundElement is null || _templateScroller is null)
        {
            ResolveTemplateParts();
        }

        // 弹窗自身不设尺寸上限，避免模板/控件属性再次裁剪。
        MaxWidth = double.PositiveInfinity;
        MaxHeight = double.PositiveInfinity;
        MinWidth = 0;
        MinHeight = 0;

        if (_templateScroller is not null)
        {
            // 外层模板滚动区禁止滚动与滚动条：内容 Grid 按视口高度排版，
            // 标题 Auto 行完整显示，内容 * 行拿到剩余高度，全部滚动交给列表自己的 ScrollViewer。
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
            // 解除主题对弹窗 BackgroundElement 的 MaxWidth/MaxHeight 限制后再写入计算尺寸。
            background.MaxWidth = double.PositiveInfinity;
            background.MaxHeight = double.PositiveInfinity;
            background.MinWidth = 0;
            background.MinHeight = 0;
            background.Width = dialogWidth;
            background.Height = dialogHeight;
            background.HorizontalAlignment = HorizontalAlignment.Center;
            background.VerticalAlignment = VerticalAlignment.Center;
        }

        // 内容自身拉伸填满模板分配到的区域，不用固定像素。
        RootGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
        RootGrid.VerticalAlignment = VerticalAlignment.Stretch;
        HistoryScrollViewer.VerticalAlignment = VerticalAlignment.Stretch;
    }
}
