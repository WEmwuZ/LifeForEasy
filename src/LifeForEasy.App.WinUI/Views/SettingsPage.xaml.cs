using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Developer;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Modules;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 设置页面。负责主题、可选功能开关、优化功能的进阶开关，
/// 以及关于区域的版本与隐私入口。
/// </summary>
public sealed partial class SettingsPage : Page
{
    private bool _initializing;

    /// <summary>
    /// 进阶开关回退时用。用户拒绝开启后把 IsOn 设回 false，
    /// 会再触发一次 Toggled，必须用这个标志避免重复处理。
    /// </summary>
    private bool _revertingAdvanced;

    /// <summary>
    /// 硬件信息开关回退时用。用户在 HWINFO 弹窗点了「不允许」后把 IsOn 设回 false，
    /// 会再触发一次 Toggled，必须用这个标志避免重复处理。
    /// </summary>
    private bool _revertingHardware;

    /// <summary>关于区域“LifeForEasy”隐藏入口的点击计数与管理员权限进入流程。</summary>
    private readonly DeveloperModeEntryFlow _developerEntryFlow;

    /// <summary>进入开发者模式流程（申请管理员权限）进行中，防止重复触发。</summary>
    private bool _developerEntryInProgress;

    public SettingsPage()
    {
        InitializeComponent();

        _initializing = true;

        var services = AppServices.Current;

        // 选中当前主题。用独立 RadioButton，避免 RadioButtons 控件
        // 在键盘移动焦点时误触发 SelectionChanged。
        var mode = services.Theme.Mode;
        ThemeSystem.IsChecked = mode == AppThemeMode.System;
        ThemeLight.IsChecked = mode == AppThemeMode.Light;
        ThemeDark.IsChecked = mode == AppThemeMode.Dark;

        GpuGuidesToggle.IsOn = services.Preferences.IsModuleEnabled(BuiltInModules.GpuGuides);
        NewsToggle.IsOn = services.Preferences.IsModuleEnabled(BuiltInModules.News);
        CatalogToggle.IsOn = services.Preferences.IsModuleEnabled(BuiltInModules.Catalog);
        HardwareToggle.IsOn = services.Preferences.IsHardwareInfoAllowed;
        AdvancedToggle.IsOn = services.Preferences.IsOptimizeAdvancedEnabled;

        // 版本号来自内容包，不在代码里硬编码，避免两处不一致。
        VersionText.Text = services.Content.Changelog.CurrentVersion;

        // 开发者模式入口：点“LifeForEasy”文本十次 → 先申请管理员权限 → 成功才进入开发者模式。
        // 授权请求在 Task.Run 中执行（阻塞等待 UAC 不占用 UI 线程）；授权成功后回到 UI 线程持久化。
        _developerEntryFlow = new DeveloperModeEntryFlow(
            services.CommunityTutorialSettings,
            ElevationDiagnostics.IsCurrentProcessElevated,
            RequestDeveloperModeElevationAsync);

        // 开发者模式区域：解锁/退出/模块开关状态变化后刷新导航项可见性；打开社区教程按钮走主窗口导航。
        DeveloperSection.StateChanged += OnDeveloperSectionStateChanged;
        DeveloperSection.OpenCommunityTutorialRequested += OnOpenCommunityTutorialRequested;
        DeveloperSection.DeveloperOptionsChanged += OnDeveloperOptionsChanged;

        _initializing = false;
    }

    private void OnDeveloperSectionStateChanged(object? sender, EventArgs e)
    {
        if (App.Current is App app)
        {
            app.MainWindow?.RefreshDeveloperModeState();
        }
    }

    private void OnOpenCommunityTutorialRequested(object? sender, EventArgs e)
    {
        if (App.Current is App app)
        {
            // 通过导航项选中入口跳转，让左侧导航同步停在「社区教程」而不是继续停留在「设置」。
            app.MainWindow?.SelectNavigationItem("community-tutorials");
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ApplyDebugStatusVisibility();
    }

    /// <summary>底部操作状态文本只在开发者开启「显示操作调试信息」时显示。</summary>
    public void ApplyDebugStatusVisibility()
    {
        DebugStatusText.Visibility = AppServices.Current.Preferences.DeveloperShowDebugStatus
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnDeveloperOptionsChanged(object? sender, EventArgs e)
    {
        ApplyDebugStatusVisibility();
        if (App.Current is App app)
        {
            app.MainWindow?.RefreshDebugStatusVisibility();
        }
    }

    /// <summary>
    /// 在后台线程申请管理员权限（仅授权，不写注册表，也不改变当前进程权限）。
    /// 会阻塞等待 UAC 与提权助手退出，绝不能在 UI 线程直接调用。
    /// </summary>
    private static Task<bool> RequestDeveloperModeElevationAsync()
    {
        return Task.Run(() =>
        {
            var request = new ElevatedRequest(
                HandshakeValidator.CreateNonce(),
                [],
                ElevatedRequest.AuthorizeOperation);
            return AppServices.Current.ElevatedLauncher.Execute(request).Success;
        });
    }

    /// <summary>
    /// 关于区域“LifeForEasy”隐藏入口点击：连续点击十次触发进入开发者模式流程；
    /// 未取得管理员权限（取消/失败/超时/助手缺失）时保持用户模式并给出提示。
    /// </summary>
    private async void OnAboutTitleClick(object sender, RoutedEventArgs e)
    {
        if (_developerEntryInProgress)
        {
            return;
        }

        // 只有恰好完成第十次连击的那一次返回 true；未达十次或已处于开发者模式时直接返回。
        var triggered = _developerEntryFlow.RecordClick(DateTimeOffset.UtcNow);
        if (!triggered)
        {
            return;
        }

        _developerEntryInProgress = true;
        AboutTitleButton.IsEnabled = false;
        try
        {
            var result = await _developerEntryFlow.TryEnterAsync();
            if (result.Entered)
            {
                DebugStatusText.Text = "已进入开发者模式。";
            }
            else if (result.Outcome == DeveloperModeEntryOutcome.AuthorizationDenied)
            {
                DebugStatusText.Text = "进入开发者模式需要管理员权限；已取消，未进入开发者模式。";
            }
        }
        catch (Exception)
        {
            // 流程内部已把授权异常视为失败；这里兜底 async void，避免异常直接抛到 UI 线程。
            DebugStatusText.Text = "进入开发者模式需要管理员权限；已取消，未进入开发者模式。";
        }
        finally
        {
            _developerEntryInProgress = false;
            AboutTitleButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// 打开「管理磁贴」二级界面。关闭后：
    ///   - 当前缓存的优化功能页立即按新偏好重载（隐藏/喜好/置顶同步）；
    ///   - 设置页状态栏给出结果反馈。
    /// 筛选只在二级界面内生效，不改动优化功能页的标签筛选偏好。
    /// </summary>
    private async void OnManageTilesClick(object sender, RoutedEventArgs e)
    {
        var dialog = new TileManagerDialog { XamlRoot = XamlRoot };
        AppServices.Current.Theme.ApplyTo(dialog);
        await dialog.ShowAsync();

        // 每次切换收藏/隐藏都立即落盘；关闭后只要打开期间有过变化就刷新优化功能页（含按 Esc 关闭）。
        if (!dialog.StateChanged)
        {
            return;
        }

        if (App.Current is App app)
        {
            app.MainWindow?.RefreshOptimizeView();
        }

        DebugStatusText.Text = $"磁贴管理已更新：喜好 {dialog.ViewModel.FavoriteCount} 个，已隐藏 {dialog.ViewModel.HiddenCount} 个。";
    }

    /// <summary>
    /// 主题选项被选中时应用。
    ///
    /// 注意：RadioButton.Checked 只在真正选中时触发，
    /// 键盘方向键移动焦点不会触发（焦点移动与选中是两回事），
    /// 因此不会出现"只是浏览选项就被改掉主题"的问题。
    /// </summary>
    private void OnThemeOptionChecked(object sender, RoutedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        if (sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out var index))
        {
            return;
        }

        var mode = (AppThemeMode)index;
        var services = AppServices.Current;

        if (services.Theme.Mode == mode)
        {
            return;
        }

        services.Theme.SetMode(mode, services.Preferences);
        DebugStatusText.Text = $"主题已切换为：{ThemeService.DisplayName(mode)}";
    }

    private void OnGpuGuidesToggled(object sender, RoutedEventArgs e)
    {
        ApplyOptionalModule(
            BuiltInModules.GpuGuides,
            GpuGuidesToggle.IsOn,
            "显卡引导");
    }

    private void OnNewsToggled(object sender, RoutedEventArgs e)
    {
        var enabled = NewsToggle.IsOn;

        ApplyOptionalModule(BuiltInModules.News, enabled, "科技资讯");

        // 科技资讯关闭时同步收起悬浮窗，避免导航项消失但窗口还留在桌面上。
        if (!enabled && App.Current is App app)
        {
            app.MainWindow?.SyncFloatingWindow();
        }
    }

    private void OnCatalogToggled(object sender, RoutedEventArgs e)
        => ApplyOptionalModule(BuiltInModules.Catalog, CatalogToggle.IsOn, "软件导航");

    /// <summary>
    /// 硬件信息开关。
    /// 关闭时不弹窗，直接落盘；开启时必须经过 HWINFO 许可弹窗，
    /// 用户点「不允许」则把开关拨回、继续保持关闭，不写入任何设置。
    /// 许可只决定硬件信息模块是否加载，与管理员权限、深度功能无关。
    /// </summary>
    private async void OnHardwareToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing || _revertingHardware)
        {
            return;
        }

        if (!HardwareToggle.IsOn)
        {
            // 关闭：不弹窗，直接落盘并隐藏硬件信息模块。
            AppServices.Current.Preferences.IsHardwareInfoAllowed = false;
            RefreshHardwareVisibility();
            DebugStatusText.Text = "已关闭硬件信息，硬件信息模块不再加载。";
            return;
        }

        // 开启：必须经过 HWINFO 许可弹窗（默认按钮是「不允许」）。
        var dialog = new HwinfoConsentDialog { XamlRoot = XamlRoot };
        AppServices.Current.Theme.ApplyTo(dialog);
        var result = await dialog.ShowAsync();

        if (result != ContentDialogResult.Primary)
        {
            // 用户点「不允许」：拨回开关，保持关闭，不写入任何设置。
            _revertingHardware = true;
            HardwareToggle.IsOn = false;
            _revertingHardware = false;

            DebugStatusText.Text = "已拒绝读取硬件信息，硬件信息保持关闭。";
            return;
        }

        AppServices.Current.Preferences.IsHardwareInfoAllowed = true;
        RefreshHardwareVisibility();
        DebugStatusText.Text = "已开启硬件信息，左侧菜单已更新。";
    }

    /// <summary>按当前硬件许可刷新左侧硬件信息导航项。</summary>
    private static void RefreshHardwareVisibility()
    {
        if (App.Current is App app)
        {
            app.MainWindow?.ApplyModuleVisibility();
        }
    }

    /// <summary>可选功能的通用开关处理。</summary>
    private void ApplyOptionalModule(string moduleId, bool enabled, string displayName)
    {
        if (_initializing)
        {
            return;
        }

        AppServices.Current.Preferences.SetModuleEnabled(moduleId, enabled);

        DebugStatusText.Text = enabled
            ? $"已启用{displayName}，左侧菜单已更新。"
            : $"已关闭{displayName}。";

        if (App.Current is App app)
        {
            app.RefreshModuleVisibility();
        }
    }

    /// <summary>
    /// 优化功能的进阶开关。
    ///
    /// 开启前必须弹全局确认：它会启用需要管理员权限、可能影响系统稳定的项。
    /// 关闭不需要任何确认，直接生效。
    /// </summary>
    private async void OnAdvancedToggled(object sender, RoutedEventArgs e)
    {
        if (_initializing || _revertingAdvanced)
        {
            return;
        }

        if (!AdvancedToggle.IsOn)
        {
            // 关闭：不弹窗，直接落盘。
            AppServices.Current.Preferences.IsOptimizeAdvancedEnabled = false;
            DebugStatusText.Text = "已关闭深度进阶，优化功能只保留安全项。";
            return;
        }

        var confirmed = await ConfirmAdvancedAsync();

        if (!confirmed)
        {
            // 用户点了「否」：拨回去，不写入任何设置。
            _revertingAdvanced = true;
            AdvancedToggle.IsOn = false;
            _revertingAdvanced = false;

            DebugStatusText.Text = "已取消：深度进阶保持关闭。";
            return;
        }

        AppServices.Current.Preferences.IsOptimizeAdvancedEnabled = true;
        DebugStatusText.Text = "已开启深度进阶，进入「优化功能」后会看到深度系统项。";
    }

    /// <summary>
    /// 全局确认弹窗。默认按钮是「否」，
    /// 避免误按回车就把高风险功能打开。
    /// </summary>
    private async Task<bool> ConfirmAdvancedAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "你是否要开启深度优化功能",
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = "开启后，「优化功能」里会出现需要管理员权限的深度系统项。"
                             + "这些项会写入系统级策略（HKLM），并对所有用户生效。",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock
                    {
                        Text = "不当组合可能损坏你的 PC：例如系统界面异常、搜索或通知功能失效。"
                             + "每一项都会先存快照，可逐次还原，但这不保证能修复所有后果。",
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["LfeDangerTextBrush"],
                    },
                },
            },
            PrimaryButtonText = "是",
            CloseButtonText = "否",
            DefaultButton = ContentDialogButton.Close,
        };

        Win11DialogChrome.ApplyOnLoaded(dialog);
        AppServices.Current.Theme.ApplyTo(dialog);

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }

    /// <summary>打开数据与隐私说明。</summary>
    private async void OnPrivacyClick(object sender, RoutedEventArgs e)
    {
        var dialog = new PrivacyDialog { XamlRoot = XamlRoot };
        AppServices.Current.Theme.ApplyTo(dialog);
        await dialog.ShowAsync();
    }

    /// <summary>打开公网隐私政策中的第三方组件与许可声明章节。</summary>
    private void OnThirdPartyNoticesClick(object sender, RoutedEventArgs e)
    {
        var result = SystemUriLauncher.Launch(AppLinks.ThirdPartyNoticesUrl);
        if (result.Succeeded)
        {
            return;
        }

        DebugStatusText.Text = "无法打开第三方许可声明页面。";
        if (App.Current is App app)
        {
            app.MainWindow?.ShowNotice(
                "无法打开第三方许可声明页面，请检查系统默认浏览器设置。",
                InfoBarSeverity.Warning);
        }
    }

    /// <summary>打开更新历史对话框。</summary>
    private async void OnChangelogClick(object sender, RoutedEventArgs e)
    {
        var changelog = AppServices.Current.Content.Changelog;

        if (!changelog.HasVersions)
        {
            DebugStatusText.Text = changelog.LoadErrors.Count > 0
                ? $"无法加载版本历史：{string.Join("；", changelog.LoadErrors)}"
                : "没有可显示的版本记录";
            return;
        }

        var dialog = new ChangelogDialog { XamlRoot = XamlRoot };
        AppServices.Current.Theme.ApplyTo(dialog);
        await dialog.ShowAsync();
    }
}
