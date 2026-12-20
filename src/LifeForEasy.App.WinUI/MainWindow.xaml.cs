using System;
using System.IO;
using System.Threading.Tasks;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.Views;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace LifeForEasy.App.WinUI;

/// <summary>主窗口。负责导航与首次启动的可跳过欢迎弹窗。</summary>
public sealed partial class MainWindow : Window
{
    /// <summary>
    /// 主窗口最小宽度（DIP）。按 1280 宽、96 DPI 设计：左侧 NavigationView 200，
    /// 内容区 32*2 边距 + 两列最小 220 磁贴与间距，再加设置页 720 最大宽度，
    /// 保证所有页面的关键按钮在窗口缩到最小时仍可完整点击。
    /// </summary>
    private const int MinWindowWidth = 900;

    /// <summary>主窗口最小高度（DIP）：标题栏 + 页头 + 标签栏 + 两行磁贴 + 状态栏。</summary>
    private const int MinWindowHeight = 620;

    private bool _welcomeShown;
    private bool _navigating;

    public MainWindow()
    {
        InitializeComponent();
        Title = "LifeForEasy";

        ApplyWindowConstraints();

        Nav.SelectionChanged += OnNavigationSelectionChanged;
        ApplyModuleVisibility();
        NavigateTo("optimize");

        Activated += OnFirstActivated;
    }

    /// <summary>
    /// 限制窗口最小尺寸，避免用户把窗口缩得过小导致关键按钮被裁切或消失。
    /// OverlappedPresenter.PreferredMinimumWidth/Height 由系统在拖动边框时强制执行。
    /// </summary>
    private void ApplyWindowConstraints()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        try
        {
            // PreferredMinimumWidth/Height 的单位是物理像素，按当前窗口 DPI 换算；
            // 同时不能超过显示器工作区，否则在小屏上窗口会被迫超出屏幕。
            var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
            var dpi = GetDpiForWindow(hwnd);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            var minWidth = Math.Min((int)Math.Round(MinWindowWidth * scale), workArea.Width);
            var minHeight = Math.Min((int)Math.Round(MinWindowHeight * scale), workArea.Height);
            presenter.PreferredMinimumWidth = minWidth;
            presenter.PreferredMinimumHeight = minHeight;

            // 首启尺寸若小于最小值，立即调整到最小值，避免初始状态就被裁切。
            var size = AppWindow.Size;
            var width = Math.Max(size.Width, minWidth);
            var height = Math.Max(size.Height, minHeight);
            if (width != size.Width || height != size.Height)
            {
                AppWindow.Resize(new SizeInt32(width, height));
            }
        }
        catch (Exception)
        {
            // 窗口限制失败不应影响启动；最坏情况只是用户仍可继续缩小窗口。
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetDpiForWindow(IntPtr hwnd);

    private async void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_welcomeShown)
        {
            return;
        }

        _welcomeShown = true;
        Activated -= OnFirstActivated;

        try
        {
            if (AppServices.Current.Preferences.IsSetupHandled)
            {
                return;
            }

            // Activated 首次触发时内容树可能还没装载完，XamlRoot 为 null，
            // ContentDialog 会直接失败。等根元素就绪再弹，否则首次启动看不到初始化。
            await WaitForXamlRootAsync();
            await ShowWelcomeDialogAsync();
        }
        catch (Exception ex)
        {
            Log("欢迎弹窗失败: " + ex);
        }
    }

    /// <summary>
    /// 等待窗口内容树装载完成。最多等 2 秒，超时则放弃本次弹窗，
    /// 但不能留下"已弹过"的标记，否则用户永远看不到初始化。
    /// </summary>
    private async Task WaitForXamlRootAsync()
    {
        for (var i = 0; i < 40; i++)
        {
            if (Content.XamlRoot is not null)
            {
                return;
            }

            await Task.Delay(50);
        }

        Log("等待 XamlRoot 超时");
    }

    /// <summary>
    /// 首次启动流程（OOBE）：
    ///   1. 欢迎弹窗：右上角「跳过初始化」可直接完全跳过；
    ///   2. 可选功能弹窗：选择是否开启软件导航、科技资讯、显卡引导（仅在未跳过初始化时出现）；
    ///   3. HWINFO 许可弹窗：允许 / 不允许读取硬件信息；
    ///   4. 感兴趣的内容：选择要在「优化功能」里展示的分类；
    ///   5. 进入「优化功能」页，此时分类可折叠、可在 OOBE 中禁用。
    /// 跳过时：默认启用全部功能（软件导航、科技资讯、显卡引导与硬件信息读取许可），
    /// 优化功能展示全部安全分类；跳过后只记录偏好，不修改任何系统设置。
    /// </summary>
    private async Task ShowWelcomeDialogAsync()
    {
        var root = Content.XamlRoot;
        if (root is null)
        {
            Log("欢迎弹窗跳过：Content.XamlRoot 为空");

            // 没弹出来就不算处理过，下次启动再试。
            _welcomeShown = false;
            Activated += OnFirstActivated;
            return;
        }

        var dialog = new FirstRunDialog { XamlRoot = root };
        AppServices.Current.Theme.ApplyTo(dialog);

        await dialog.ShowAsync();
        var preferences = AppServices.Current.Preferences;

        if (dialog.WasSkipped)
        {
            // 完全跳过初始化：默认启用全部功能，优化功能默认全选展示全部安全分类。
            preferences.WasSkipped = true;
            preferences.IsHardwareInfoAllowed = true;
            preferences.SetModuleEnabled(Core.Modules.BuiltInModules.GpuGuides, true);
            preferences.SetModuleEnabled(Core.Modules.BuiltInModules.News, true);
            preferences.SetModuleEnabled(Core.Modules.BuiltInModules.Catalog, true);
            preferences.IncludeUnselectedCategories = true;
            preferences.InterestedCategories = [];
            preferences.ExcludedCategories = [];
            preferences.IsSetupHandled = true;
            ApplyModuleVisibility();
            SelectNavigationItem("optimize", oobe: false);
            ShowNotice("已跳过初始化。已默认启用全部功能，优化功能已展示全部安全项。");
            return;
        }

        // 可选功能弹窗：紧接在欢迎弹窗之后、HWINFO 许可弹窗之前。
        // FirstRunDialog 点「跳过初始化」时已在上方直接返回，因此会完全跳过本弹窗与后续步骤。
        var optionalDialog = new OptionalFeaturesDialog { XamlRoot = root };
        AppServices.Current.Theme.ApplyTo(optionalDialog);
        var optionalResult = await optionalDialog.ShowAsync();
        preferences.ApplyOptionalFeatures(optionalResult == ContentDialogResult.Primary, optionalDialog.Selection);

        // 点「下一步」后按当前偏好刷新一次导航，立即体现三项选择；
        // 后续步骤里偏好变化时还会再次刷新。
        ApplyModuleVisibility();

        // HWINFO 允许弹窗：只有主按钮「允许」才允许读取硬件信息。
        var consentDialog = new HwinfoConsentDialog { XamlRoot = root };
        AppServices.Current.Theme.ApplyTo(consentDialog);
        var consentResult = await consentDialog.ShowAsync();
        preferences.IsHardwareInfoAllowed = consentResult == ContentDialogResult.Primary;

        // 感兴趣的内容：无论允许还是不允许都会进入。
        var interestsDialog = new InterestsDialog { XamlRoot = root };
        AppServices.Current.Theme.ApplyTo(interestsDialog);
        await interestsDialog.ShowAsync();
        var selected = interestsDialog.SelectedCategories;
        preferences.InterestedCategories = selected;
        // 兴趣弹窗默认全选所有分类；用户主动取消的分类写入排除列表，
        // 优化功能页顶部对应标签默认取消选中，可随时再点选恢复。
        var allSafe = Core.Setup.SetupSteps.All
            .Where(s => !s.IsAdvanced)
            .Select(s => s.CategoryId);
        preferences.ExcludedCategories = allSafe
            .Where(id => !selected.Contains(id))
            .ToList();
        preferences.IncludeUnselectedCategories = false;
        preferences.IsSetupHandled = true;

        ApplyModuleVisibility();
        SelectNavigationItem("optimize", oobe: true);
    }

    /// <summary>
    /// 按模块默认开关控制导航项可见性，并同步科技资讯服务的启停。
    /// 显卡引导、科技资讯、软件导航都是可选功能：注册表/模块默认关闭；
    /// 首次启动「可选功能」弹窗默认选中软件导航与科技资讯，点「下一步」写入选择；
    /// 跳过初始化时按 A0.021-Fix1 约定默认启用全部功能；之后在设置 → 可选功能里随时开关。
    /// </summary>
    public void ApplyModuleVisibility()
    {
        var preferences = AppServices.Current.Preferences;

        // 不允许读取硬件信息时不加载硬件信息模块，导航项与页面一起隐藏。
        HardwareNavItem.Visibility = ToVisibility(preferences.IsHardwareInfoAllowed);

        GpuGuidesItem.Visibility = ToVisibility(
            preferences.IsModuleEnabled(Core.Modules.BuiltInModules.GpuGuides));

        var newsEnabled = preferences.IsModuleEnabled(Core.Modules.BuiltInModules.News);
        NewsNavItem.Visibility = ToVisibility(newsEnabled);

        // 资讯定时刷新严格跟随模块开关：启用时立即开始/恢复，关闭时停止后续请求并清空内存缓存。
        if (newsEnabled)
        {
            AppServices.Current.News.Start();
        }
        else
        {
            AppServices.Current.News.Stop();
        }

        CatalogItem.Visibility = ToVisibility(
            preferences.IsModuleEnabled(Core.Modules.BuiltInModules.Catalog));

        // 社区教程仅在开发者模式且模块启用时出现在左侧导航；默认不可见，非开发者模式不暴露入口。
        CommunityTutorialNavItem.Visibility = ToVisibility(
            AppServices.Current.CommunityTutorialSettings.IsModuleAvailable);
    }

    /// <summary>
    /// 磁贴管理二级界面关闭后有状态变化时，刷新已缓存的优化功能页：
    /// 按最新偏好重载（置顶顺序、隐藏项立即生效）。当前不在优化功能页时，
    /// 之后导航到该页会由 OnNavigatedTo 重新载入。
    /// </summary>
    public void RefreshOptimizeView()
    {
        if (ContentFrame.Content is OptimizePage optimize)
        {
            optimize.ViewModel.Reload();
        }
    }

    /// <summary>设置页切换“软件导航 · 磁贴样式”后，若软件导航页当前已缓存则立即同步。</summary>
    public void ReloadCatalogTileStyle()
    {
        if (ContentFrame.Content is CatalogPage catalog)
        {
            catalog.ViewModel.ReloadTileStyle();
        }
    }

    /// <summary>
    /// 开发者切换“显示操作调试信息”后，立即刷新当前页面与可能打开的悬浮窗底部状态文本可见性。
    /// 其它缓存页面在下次 OnNavigatedTo 时按最新偏好应用。
    /// </summary>
    public void RefreshDebugStatusVisibility()
    {
        switch (ContentFrame.Content)
        {
            case SettingsPage settings:
                settings.ApplyDebugStatusVisibility();
                break;
            case OptimizePage optimize:
                optimize.ApplyDebugStatusVisibility();
                break;
            case CatalogPage catalog:
                catalog.ApplyDebugStatusVisibility();
                break;
            case NewsPage news:
                news.ApplyDebugStatusVisibility();
                break;
            case HardwarePage hardware:
                hardware.ApplyDebugStatusVisibility();
                break;
            case GpuGuidePage gpu:
                gpu.ApplyDebugStatusVisibility();
                break;
        }

        _floatingWindow?.ApplyDebugStatusVisibility();
    }

    /// <summary>
    /// 开发者模式或社区教程模块可用性变化后刷新入口与导航：
    /// 可用性消失（退出开发者模式/关闭模块）且当前正停留在社区教程页时离开该页；
    /// 再刷新导航项可见性。
    /// </summary>
    public void RefreshDeveloperModeState()
    {
        var available = AppServices.Current.CommunityTutorialSettings.IsModuleAvailable;
        if (!available && ContentFrame.Content is CommunityTutorialPage)
        {
            SelectNavigationItem("optimize", oobe: false);
        }

        ApplyModuleVisibility();
    }

    private static Visibility ToVisibility(bool visible)
        => visible ? Visibility.Visible : Visibility.Collapsed;

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_navigating)
        {
            return;
        }

        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            // 用户主动点击导航时不再处于 OOBE 模式，优化功能页分类禁用随之退出。
            NavigateTo(tag);
        }
    }

    /// <summary>按模块标识导航。</summary>
    public void NavigateTo(string tag, bool oobe = false)
    {
        // 硬件信息未获允许时，任何路径都不能加载硬件信息页。
        if (tag == "hardware" && !AppServices.Current.Preferences.IsHardwareInfoAllowed)
        {
            ShowNotice("未允许读取硬件信息，硬件信息模块未加载。");
            return;
        }

        // 社区教程模块仅开发者模式且模块启用时可加载；直接导航也会被守卫拦截。
        if (tag == "community-tutorials" && !AppServices.Current.CommunityTutorialSettings.IsModuleAvailable)
        {
            ShowNotice("社区教程模块仅在开发者模式下启用。");
            return;
        }

        var target = ResolvePageType(tag);
        var targetOobe = target == typeof(OptimizePage) && oobe;
        if (ContentFrame.CurrentSourcePageType == target)
        {
            // 同一页面重复导航：显式通知页面刷新。
            if (ContentFrame.Content is OptimizePage optimize)
            {
                optimize.ViewModel.SetOobeMode(targetOobe);
                optimize.ViewModel.Reload();
            }

            return;
        }

        ContentFrame.Navigate(target, targetOobe);

        if (target == typeof(PlaceholderPage) && ContentFrame.Content is PlaceholderPage placeholder)
        {
            placeholder.SetTitle(ResolveTitle(tag));
        }
    }

    private static Type ResolvePageType(string tag) => tag switch
    {
        "hardware" => typeof(HardwarePage),
        "optimize" => typeof(OptimizePage),
        "gpu-guides" => typeof(GpuGuidePage),
        "catalog" => typeof(CatalogPage),
        "news" => typeof(NewsPage),
        "community-tutorials" => typeof(CommunityTutorialPage),
        "settings" => typeof(SettingsPage),
        _ => typeof(PlaceholderPage),
    };

    private static string ResolveTitle(string tag) => tag switch
    {
        "gpu-guides" => "显卡引导",
        "news" => "科技资讯",
        "community-tutorials" => "社区教程",
        "settings" => "设置",
        _ => "LifeForEasy",
    };

    /// <summary>
    /// 以导航项选中入口切换页面（程序内部跳转也走这里），保证左侧导航高亮与内容页一致。
    /// </summary>
    public void SelectNavigationItem(string tag, bool oobe = false)
    {
        foreach (var raw in Nav.MenuItems)
        {
            if (raw is NavigationViewItem item && item.Tag as string == tag)
            {
                _navigating = true;
                Nav.SelectedItem = item;
                _navigating = false;
                NavigateTo(tag, oobe);
                return;
            }
        }
    }

    private NewsGlassFloatingWindow? _floatingWindow;

    /// <summary>当前悬浮窗实例，未打开时为 null。</summary>
    public NewsGlassFloatingWindow? FloatingNewsWindow => _floatingWindow;

    /// <summary>
    /// 按当前模式显示或关闭悬浮窗。
    /// 固定态与未固定态都显示悬浮窗，内嵌态则关闭。
    /// </summary>
    public void SyncFloatingWindow()
    {
        // 科技资讯是可选功能，关闭时不应残留悬浮窗。
        if (!AppServices.Current.Preferences.IsModuleEnabled(Core.Modules.BuiltInModules.News))
        {
            if (_floatingWindow is not null)
            {
                _floatingWindow.Close();
                _floatingWindow = null;
            }

            return;
        }

        var vm = AppServices.Current.SharedNews;

        if (vm.IsFloating)
        {
            var created = false;
            if (_floatingWindow is null)
            {
                try
                {
                    _floatingWindow = new NewsGlassFloatingWindow();
                    AppServices.Current.Theme.ApplyTo(_floatingWindow);
                    _floatingWindow.Closed += (_, _) => _floatingWindow = null;
                    created = true;
                }
                catch (Exception ex)
                {
                    // 窗口初始化失败时不能把异常抛在 async void 事件处理器外：
                    // 回滚展示状态并给出可见提示，避免"按钮变成收回到主界面但没有窗口"。
                    _floatingWindow = null;
                    vm.TrySetMode(Core.News.NewsDisplayMode.Embedded);
                    Log("悬浮窗创建失败: " + ex);
                    ShowNotice("悬浮窗打开失败：" + ex.Message, InfoBarSeverity.Error);
                    return;
                }
            }

            // 未固定态保持原有激活；固定态只允许点击固定按钮交互，
            // 除首次创建显示窗口外，后续同步不得主动选中/激活固定态悬浮窗。
            if (!vm.IsPinned || created)
            {
                _floatingWindow.Activate();
            }
        }
        else if (_floatingWindow is not null)
        {
            _floatingWindow.Close();
            _floatingWindow = null;
        }
    }

    /// <summary>在顶部显示提示条。</summary>
    public void ShowNotice(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        Notice.Message = message;
        Notice.Severity = severity;
        Notice.IsOpen = true;
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "LifeForEasy-crash.log");
            File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // 日志写入失败不影响主流程。
        }
    }
}
