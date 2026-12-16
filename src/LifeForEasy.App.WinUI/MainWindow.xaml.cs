using System;
using System.IO;
using System.Threading.Tasks;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI;

/// <summary>主窗口。负责导航与首次启动的可跳过欢迎弹窗。</summary>
public sealed partial class MainWindow : Window
{
    private bool _welcomeShown;
    private bool _navigating;

    public MainWindow()
    {
        InitializeComponent();
        Title = "LifeForEasy";

        Nav.SelectionChanged += OnNavigationSelectionChanged;
        ApplyModuleVisibility();
        NavigateTo("optimize");

        Activated += OnFirstActivated;
    }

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
    ///   1. 欢迎弹窗：右上角 Skip 可直接完全跳过；
    ///   2. HWINFO 许可弹窗：允许 / 不允许读取硬件信息；
    ///   3. 感兴趣的内容：选择要在「优化功能」里展示的分类；
    ///   4. 进入「优化功能」页，此时分类可折叠、可在 OOBE 中禁用。
    /// 跳过时：默认不允许读取硬件信息、优化功能展示全部安全分类。
    /// 跳过后只记录偏好，不修改任何系统设置。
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
            // 完全跳过：HWINFO 默认不允许，优化功能默认全部展示。
            preferences.WasSkipped = true;
            preferences.IsHardwareInfoAllowed = false;
            preferences.IncludeUnselectedCategories = true;
            preferences.InterestedCategories = [];
            preferences.ExcludedCategories = [];
            preferences.IsSetupHandled = true;
            ApplyModuleVisibility();
            SelectNavigationItem("optimize", oobe: false);
            ShowNotice("已跳过初始化。硬件信息未启用，优化功能已展示全部安全项。");
            return;
        }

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
        // 优化功能页顶部直接展示分类标签：OOBE 里未选中的分类默认取消选中，用户可随时再点选。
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
    /// 按模块默认开关控制导航项可见性。
    /// 显卡引导、科技资讯、软件导航都是可选功能，默认关闭，
    /// 需用户在设置 → 可选功能里启用。
    /// </summary>
    public void ApplyModuleVisibility()
    {
        var preferences = AppServices.Current.Preferences;

        // 不允许读取硬件信息时不加载硬件信息模块，导航项与页面一起隐藏。
        HardwareNavItem.Visibility = ToVisibility(preferences.IsHardwareInfoAllowed);

        GpuGuidesItem.Visibility = ToVisibility(
            preferences.IsModuleEnabled(Core.Modules.BuiltInModules.GpuGuides));

        NewsNavItem.Visibility = ToVisibility(
            preferences.IsModuleEnabled(Core.Modules.BuiltInModules.News));

        CatalogItem.Visibility = ToVisibility(
            preferences.IsModuleEnabled(Core.Modules.BuiltInModules.Catalog));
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
        "settings" => typeof(SettingsPage),
        _ => typeof(PlaceholderPage),
    };

    private static string ResolveTitle(string tag) => tag switch
    {
        "gpu-guides" => "显卡引导",
        "news" => "科技资讯",
        "settings" => "设置",
        _ => "LifeForEasy",
    };

    private void SelectNavigationItem(string tag, bool oobe = false)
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

    private NewsFloatingWindow? _floatingWindow;

    /// <summary>当前悬浮窗实例，未打开时为 null。</summary>
    public NewsFloatingWindow? FloatingNewsWindow => _floatingWindow;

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
            if (_floatingWindow is null)
            {
                _floatingWindow = new NewsFloatingWindow();
                AppServices.Current.Theme.ApplyTo(_floatingWindow);
                _floatingWindow.Closed += (_, _) => _floatingWindow = null;
            }

            _floatingWindow.Activate();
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
