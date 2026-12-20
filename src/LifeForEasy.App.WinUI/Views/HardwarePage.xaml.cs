using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System.Collections.Generic;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 硬件信息页面。
///
/// 生命周期约定：
///   - 页面使用 NavigationCacheMode=Required，Frame 会复用同一个实例；
///     Loaded 在每次进入（包括返回、重新显示）时都会触发，不依赖构造器只跑一次；
///   - 首次打开（已允许读取硬件信息且首次管理员许可弹窗尚未处理）时，Loaded 走
///     ViewModel.EnsureLoadedAsync：先弹出 HardwareAdminConsentDialog 询问是否允许申请管理员权限，
///     弹窗期间不启动普通 WMI / DXGI 探测；允许后直接以管理员权限只读采集，不允许或 UAC 未通过
///     则以普通权限有限模式读取并提示进阶内容需要管理员权限；
///     已处理过（Privacy.HardwareAdminPromptHandled=true）时保持现状：Loaded 自动普通探测；
///   - Loaded 触发的检测经过 ViewModel 的单飞任务（DetectAsync 返回进行中的同一个任务），
///     因此重复触发不会启动第二份采集、不会互相阻塞，也不会丢失结束状态回调；
///     首次引导另有独立单飞任务，Loaded 与 OnNavigatedTo 重复触发不会弹出第二个许可弹窗；
///   - OnNavigatedTo 时把 ViewModel 绑定到当前页面发起的提权请求，
///     由 ViewModel 统一做单飞与状态复位，即使异步 void 事件回调无法被等待也不会卡住按钮。
///
/// 仪表盘布局（A0.020）：
///   - 两种视图（仪表盘 / 经典分组卡片）只是同一 ViewModel 的两套展示，切换只改 ViewModel 的展示属性与偏好，
///     不调用检测、不重置首次许可状态机、不受影响 StatusText/InfoBar 等状态；
///   - 仪表盘侧栏点击只做「选中态 + 滚动定位」：概览滚到顶部，分组项滚到明细表对应分组卡片；
///   - 窄屏（仪表盘可用宽度 &lt; 960）把深色 rail 收到顶部横向条（内部横向滚动兜底），图表区改为单列，
///     避免主窗口最小宽度 900 时被 240px rail 挤出横向滚动。
/// </summary>
public sealed partial class HardwarePage : Page
{
    private readonly Dictionary<string, FrameworkElement> _dashboardGroupCards = new(StringComparer.Ordinal);
    private bool _dashboardResponsiveInitialized;
    private bool _dashboardNarrow;

    public HardwarePage()
    {
        ViewModel = new HardwareViewModel();
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>页面展示模型。</summary>
    public HardwareViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // 单例 ViewModel 与页面生命周期一致；重新导航进入时按当前许可与已有状态继续工作。
        ViewModel.RefreshFromPreferences();
        ApplyDebugStatusVisibility();
    }

    /// <summary>底部操作调试文本默认隐藏（经典与仪表盘两套视图），仅开发者开启后可见。</summary>
    public void ApplyDebugStatusVisibility()
    {
        var visibility = AppServices.Current.Preferences.DeveloperShowDebugStatus
            ? Visibility.Visible
            : Visibility.Collapsed;
        ClassicCollectionStatusText.Visibility = visibility;
        ClassicStatusText.Visibility = visibility;
        DashboardCollectionStatusText.Visibility = visibility;
        DashboardStatusText.Visibility = visibility;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.EnsureLoadedAsync(ShowAdminConsentAsync);
        }
        catch (Exception ex)
        {
            // ViewModel 内部已兜住探测异常；这里只防御异步 void 之外的意外，保证不出现未处理异常。
            System.Diagnostics.Debug.WriteLine($"硬件信息页加载检测异常：{ex}");
        }
    }

    /// <summary>
    /// 首次打开硬件信息页时的管理员许可弹窗：返回 true 表示用户点「允许」（同意弹出 UAC），
    /// 返回 false 表示点「不允许」或直接关闭弹窗。
    /// ContentDialog 必须在 XamlRoot 非 null 时构造，主题通过 Theme.ApplyTo 显式应用。
    /// </summary>
    private async Task<bool> ShowAdminConsentAsync()
    {
        // Loaded 触发时根元素通常已就绪；极端情况下 XamlRoot 尚未挂载，等待一小段时间再弹。
        for (var attempt = 0; attempt < 40 && XamlRoot is null; attempt++)
        {
            await Task.Delay(50);
        }

        var root = XamlRoot;
        if (root is null)
        {
            return false;
        }

        var dialog = new HardwareAdminConsentDialog
        {
            XamlRoot = root,
        };
        AppServices.Current.Theme.ApplyTo(dialog);
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await ViewModel.DetectAsync();

    /// <summary>
    /// 模块内页头「仪表盘布局」开关：立即切换视图并写入偏好；不影响任何检测/权限/提示条状态。
    /// </summary>
    private void OnToggleDashboardLayoutClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ToggleDashboardLayout();
    }

    /// <summary>
    /// 仪表盘侧栏导航项点击：更新 ViewModel 选中态（白 10% 底 + 纯白），并滚动定位到对应分区。
    /// 不触发任何硬件采集。
    /// </summary>
    private void OnDashboardNavItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string key } || !ViewModel.SelectDashboardSection(key))
        {
            return;
        }

        ScrollToDashboardSection(key);
    }

    private void ScrollToDashboardSection(string key)
    {
        if (string.Equals(key, "overview", StringComparison.Ordinal))
        {
            // 概览：回到主内容顶部（禁用动画，尊重减少动态效果）。
            DashboardScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
            return;
        }

        if (_dashboardGroupCards.TryGetValue(key, out var card))
        {
            card.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            return;
        }

        // 尚未检测 / 空报告时明细分组卡片不存在：滚动到明细区块，其空态卡片会给出提示。
        DashboardDetailSection.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    /// <summary>
    /// 明细表分组卡片登记到字典（用于侧栏点击滚动定位到对应分组）。
    /// 仪表盘明细表使用非虚拟化 ItemsControl，每个分组卡片加载时都会触发 Loaded。
    /// </summary>
    private void OnDashboardGroupCardLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.Tag is string key)
        {
            _dashboardGroupCards[key] = element;
        }
    }

    private void OnDashboardGroupCardUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element
            && element.Tag is string key
            && _dashboardGroupCards.TryGetValue(key, out var current)
            && ReferenceEquals(current, element))
        {
            _dashboardGroupCards.Remove(key);
        }
    }

    private void OnDashboardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 仪表盘隐藏时框架可能把尺寸压到 0：忽略，避免切回经典布局时误把仪表盘内部状态改成窄屏。
        if (e.NewSize.Width <= 0)
        {
            return;
        }

        ApplyDashboardResponsive(e.NewSize.Width < 960);
    }

    /// <summary>
    /// 仪表盘响应式适配：宽度 &lt; 960 时 rail 收为顶部横向条、图表区改单列；否则恢复左侧 240 rail 与 2:1 两栏。
    /// 只调整仪表盘内部布局，不触碰经典视图与 ViewModel 状态。
    /// </summary>
    private void ApplyDashboardResponsive(bool narrow)
    {
        if (_dashboardResponsiveInitialized && _dashboardNarrow == narrow)
        {
            return;
        }

        _dashboardResponsiveInitialized = true;
        _dashboardNarrow = narrow;

        var rows = DashboardLayout.RowDefinitions;
        var columns = DashboardLayout.ColumnDefinitions;
        rows.Clear();
        columns.Clear();

        if (narrow)
        {
            // 窄屏：rail 占第 0 行（顶部横向条），主内容占满第 1 行。
            rows.Add(new RowDefinition { Height = GridLength.Auto });
            rows.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            columns.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid.SetRow(DashboardRail, 0);
            Grid.SetColumn(DashboardRail, 0);
            Grid.SetRowSpan(DashboardRail, 1);
            Grid.SetColumnSpan(DashboardRail, 1);

            Grid.SetRow(DashboardMainRegion, 1);
            Grid.SetColumn(DashboardMainRegion, 0);
            Grid.SetRowSpan(DashboardMainRegion, 1);
            Grid.SetColumnSpan(DashboardMainRegion, 1);

            // rail 内部：隐藏副标题与分隔线，导航由纵向改为横向；横向滚动条只出现在 rail 自己内部。
            RailSubtitle.Visibility = Visibility.Collapsed;
            RailDivider.Visibility = Visibility.Collapsed;
            RailInner.Padding = new Thickness(16, 12, 16, 12);
            RailInner.RowSpacing = 8;
            RailScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            RailScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            RailScroll.Margin = new Thickness(0);
            if (DashboardNavRepeater.Layout is StackLayout navLayout)
            {
                navLayout.Orientation = Orientation.Horizontal;
                navLayout.Spacing = 4;
            }

            // 图表区：只保留一列；左栏（两份图表卡）在上，辅助信息卡在下。
            var chartColumns = DashboardChartsGrid.ColumnDefinitions;
            chartColumns.Clear();
            chartColumns.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            DashboardChartsGrid.ColumnSpacing = 16;
            DashboardChartsGrid.RowSpacing = 16;
            Grid.SetRow(DashboardChartsLeft, 0);
            Grid.SetColumn(DashboardChartsLeft, 0);
            Grid.SetColumnSpan(DashboardChartsLeft, 1);
            Grid.SetRow(DashboardAuxCard, 1);
            Grid.SetColumn(DashboardAuxCard, 0);
            Grid.SetColumnSpan(DashboardAuxCard, 1);
            DashboardAuxCard.VerticalAlignment = VerticalAlignment.Top;
        }
        else
        {
            // 宽屏：240px 深色 rail 固定在左，主内容在右；rail 占满整列高度。
            rows.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            columns.Add(new ColumnDefinition { Width = new GridLength(240) });
            columns.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid.SetRow(DashboardRail, 0);
            Grid.SetColumn(DashboardRail, 0);
            Grid.SetRowSpan(DashboardRail, 1);
            Grid.SetColumnSpan(DashboardRail, 1);

            Grid.SetRow(DashboardMainRegion, 0);
            Grid.SetColumn(DashboardMainRegion, 1);
            Grid.SetRowSpan(DashboardMainRegion, 1);
            Grid.SetColumnSpan(DashboardMainRegion, 1);

            RailSubtitle.Visibility = Visibility.Visible;
            RailDivider.Visibility = Visibility.Visible;
            RailInner.Padding = new Thickness(16, 20, 16, 16);
            RailInner.RowSpacing = 16;
            RailScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            RailScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            RailScroll.Margin = new Thickness(0);
            if (DashboardNavRepeater.Layout is StackLayout navLayout)
            {
                navLayout.Orientation = Orientation.Vertical;
                navLayout.Spacing = 4;
            }

            // 图表区：恢复 2:1 两栏，辅助信息卡与左列等高。
            var chartColumns = DashboardChartsGrid.ColumnDefinitions;
            chartColumns.Clear();
            chartColumns.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            chartColumns.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            DashboardChartsGrid.ColumnSpacing = 16;
            DashboardChartsGrid.RowSpacing = 0;
            Grid.SetRow(DashboardChartsLeft, 0);
            Grid.SetColumn(DashboardChartsLeft, 0);
            Grid.SetColumnSpan(DashboardChartsLeft, 1);
            Grid.SetRow(DashboardAuxCard, 0);
            Grid.SetColumn(DashboardAuxCard, 1);
            Grid.SetColumnSpan(DashboardAuxCard, 1);
            DashboardAuxCard.VerticalAlignment = VerticalAlignment.Stretch;
        }
    }

    /// <summary>
    /// “申请权限”按钮：触发 UAC，由已提权的助手进程执行只读硬件采集并合并结果。
    /// 授权成功后界面会自动刷新；取消或失败只更新状态提示。
    /// 提权请求与随后的重新采集都在 ViewModel 内部完成并在 finally 中复位状态。
    /// </summary>
    private async void OnRequestPermissionClick(object sender, RoutedEventArgs e)
        => await ViewModel.RequestAdminProbeAsync();

    /// <summary>
    /// 非 Retail 渠道的说明弹窗。信息图标只在检测到非 Retail 渠道时显示，
    /// Retail 系统不会出现该按钮。
    /// </summary>
    private async void OnNonRetailInfoClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsNonRetail)
        {
            return;
        }

        var channel = string.IsNullOrWhiteSpace(ViewModel.ChannelText)
            ? "非 Retail 渠道"
            : ViewModel.ChannelText;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "当前系统并非官方 Retail 渠道",
            CloseButtonText = "知道了",
            DefaultButton = ContentDialogButton.Close,
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"当前检测到系统渠道：{channel}。",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = "当前系统并非官方 Retail 渠道的系统，可能会出现不稳定和未知问题。",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = "建议使用官方 Retail 渠道的最新系统。",
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)Application.Current.Resources["LfeDangerTextBrush"],
                    },
                },
            },
        };

        Win11DialogChrome.ApplyOnLoaded(dialog);
        AppServices.Current.Theme.ApplyTo(dialog);
        await dialog.ShowAsync();
    }
}
