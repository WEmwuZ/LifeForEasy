using System.Diagnostics;
using System.IO;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Developer;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Guides;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 开发者模式区域（供 SettingsPage 以 &lt;views:DeveloperModeSection /&gt; 嵌入）。
/// 非开发者模式：整个区域折叠，不出现任何开发者/社区教程字样或入口（隐藏入口在 SettingsPage 关于区域）。
/// 开发者模式：显示开发者模式状态、模块开关、退出按钮与真实运行的开发者信息；
/// 只有 <see cref="CommunityTutorialSettings.IsModuleAvailable"/> 为 true 时才显示“打开社区教程”按钮。
/// </summary>
public sealed partial class DeveloperModeSection : UserControl
{
    /// <summary>主窗口与崩溃入口写入的崩溃日志文件名，位于 <see cref="Path.GetTempPath"/> 返回的目录下。</summary>
    private const string CrashLogFileName = "LifeForEasy-crash.log";

    /// <summary>外部注入的开发者/模块状态；默认使用进程内共享实例。</summary>
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(
        nameof(Settings),
        typeof(CommunityTutorialSettings),
        typeof(DeveloperModeSection),
        new PropertyMetadata(null, OnSettingsPropertyChanged));

    private CommunityTutorialSettings? _settings;
    private bool _updatingUi;

    public DeveloperModeSection()
    {
        InitializeComponent();
        Settings = CommunityTutorialPreferences.SharedSettings;
        Loaded += OnLoaded;
    }

    /// <summary>外部注入的开发者/模块状态。</summary>
    public CommunityTutorialSettings? Settings
    {
        get => (CommunityTutorialSettings?)GetValue(SettingsProperty);
        set => SetValue(SettingsProperty, value);
    }

    /// <summary>宿主请求打开社区教程页面（模块可用且用户点击入口时触发）。</summary>
    public event EventHandler? OpenCommunityTutorialRequested;

    /// <summary>开发者模式或模块开关发生变化时触发，宿主可用来刷新导航可见性。</summary>
    public event EventHandler? StateChanged;

    /// <summary>开发者调试选项发生变化时触发，宿主可用来刷新受影响的页面/窗口。</summary>
    public event EventHandler? DeveloperOptionsChanged;

    /// <summary>当前是否处于开发者模式。</summary>
    public bool IsDeveloperModeEnabled => _settings?.DeveloperModeEnabled == true;

    /// <summary>当前社区教程模块是否可用（仅开发者模式且模块启用）。</summary>
    public bool IsTutorialAvailable => _settings?.IsModuleAvailable == true;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 每次页面进入可视树时刷新一次，确保开发者信息是当前进程的真实值。
        RefreshUi();
    }

    private static void OnSettingsPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DeveloperModeSection section)
        {
            section.AttachSettings(e.NewValue as CommunityTutorialSettings);
        }
    }

    private void AttachSettings(CommunityTutorialSettings? settings)
    {
        if (ReferenceEquals(_settings, settings))
        {
            return;
        }

        if (_settings is not null)
        {
            _settings.Changed -= OnSettingsChanged;
        }

        _settings = settings;
        if (_settings is not null)
        {
            _settings.Changed += OnSettingsChanged;
        }

        RefreshUi();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        RefreshUi();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>根据当前状态刷新所有可见性、开关与文案。</summary>
    public void RefreshUi()
    {
        _updatingUi = true;
        try
        {
            var settings = _settings;
            var developerMode = settings?.DeveloperModeEnabled == true;
            var moduleStored = settings?.CommunityTutorialModuleEnabled == true;
            var available = settings?.IsModuleAvailable == true;

            // 非开发者模式：整个可见区域完全折叠，不出现任何开发者内容；入口在 SettingsPage 的关于区域。
            DeveloperArea.Visibility = developerMode ? Visibility.Visible : Visibility.Collapsed;

            DeveloperStateText.Text = developerMode
                ? "已进入开发者模式。此模式仅在本机生效，可随时退出。"
                : "未进入开发者模式。";

            ModuleToggle.IsOn = moduleStored;
            ModuleStateText.Text = moduleStored
                ? "模块已启用（仅开发者模式下生效，内容为离线预设示例）。"
                : "模块已关闭。";

            // 调试开关按当前偏好同步（_updatingUi 保护下不会触发写回）。
            var preferences = AppServices.Current.Preferences;
            CatalogLegacyListToggle.IsOn = !preferences.CatalogTileStyleEnabled;
            FullChangelogToggle.IsOn = preferences.DeveloperShowFullChangelog;
            ShowDebugStatusToggle.IsOn = preferences.DeveloperShowDebugStatus;
            ShowOptimizeStyleToggle.IsOn = preferences.DeveloperShowOptimizeStyle;

            // 显卡模拟读取下拉：按当前偏好恢复选中项（事件在 _updatingUi 保护下忽略）。
            var simulated = GpuGuideSimulation.Normalize(AppServices.Current.Preferences.SimulatedGpuVendor);
            for (var i = 0; i < GpuSimulationCombo.Items.Count; i++)
            {
                if (GpuSimulationCombo.Items[i] is ComboBoxItem { Tag: string tag }
                    && Enum.TryParse<GpuVendorSimulation>(tag, out var option)
                    && option == simulated)
                {
                    GpuSimulationCombo.SelectedIndex = i;
                    break;
                }
            }

            // 入口仅在“开发者模式 且 模块启用”时可见。
            OpenTutorialButton.Visibility = available ? Visibility.Visible : Visibility.Collapsed;

            if (!developerMode)
            {
                DeveloperNotice.IsOpen = false;
                InfoActionNotice.IsOpen = false;
            }
            else
            {
                RefreshDeveloperInfo();

                if (!moduleStored)
                {
                    DeveloperNotice.IsOpen = true;
                    DeveloperNotice.Message = "社区教程模块已关闭，入口已隐藏。重新启用后可再次打开。";
                }
            }
        }
        finally
        {
            _updatingUi = false;
        }
    }

    /// <summary>刷新“开发者信息”：只展示当前进程真实值，不编造。</summary>
    private void RefreshDeveloperInfo()
    {
        var services = AppServices.Current;
        InfoVersionText.Text = services.Content.Changelog.CurrentVersion;

        InfoElevationText.Text = ElevationDiagnostics.IsCurrentProcessElevated()
            ? "是（当前进程已以管理员身份运行）"
            : "否（当前进程未以管理员身份运行）";

        try
        {
            InfoBaseDirectoryText.Text = AppContext.BaseDirectory;
        }
        catch (Exception)
        {
            InfoBaseDirectoryText.Text = "（无法读取运行目录）";
        }

        try
        {
            InfoCrashLogText.Text = Path.Combine(Path.GetTempPath(), CrashLogFileName);
        }
        catch (Exception)
        {
            InfoCrashLogText.Text = "（无法读取日志位置）";
        }
    }

    private void OnModuleToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingUi || _settings is null)
        {
            return;
        }

        var enabled = ModuleToggle.IsOn;
        _settings.SetCommunityTutorialModuleEnabled(enabled);

        DeveloperNotice.IsOpen = true;
        DeveloperNotice.Message = enabled
            ? "社区教程模块已启用，入口已显示。"
            : "社区教程模块已关闭，入口已隐藏。";
    }

    /// <summary>开发者模式「显卡模拟读取」选择变化：写入偏好，显卡引导页下次进入时按所选厂商模拟。</summary>
    private void OnGpuSimulationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        if (GpuSimulationCombo.SelectedItem is not ComboBoxItem { Tag: string tag }
            || !Enum.TryParse<GpuVendorSimulation>(tag, out var option))
        {
            return;
        }

        option = GpuGuideSimulation.Normalize(option);
        AppServices.Current.Preferences.SimulatedGpuVendor = option;
        DeveloperNotice.IsOpen = true;
        DeveloperNotice.Message = option == GpuVendorSimulation.Local
            ? "显卡模拟读取已切回「本机」，显卡引导将恢复本机检测。"
            : $"显卡模拟读取已设为「{GpuGuideSimulation.DisplayName(option)}」，显卡引导将按该厂商识别并展示全部建议内容。";
    }

    private void OnExitDeveloperModeClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
        {
            return;
        }

        // 退出只写开发者模式键；模块开关的存储值保持不变，再次进入时恢复用户之前的选择。
        _settings.ExitDeveloperMode();
    }

    /// <summary>软件导航「旧列表模式（调试）」：开启时关闭磁贴样式并恢复旧列表布局。</summary>
    private void OnCatalogLegacyListToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        var legacyList = CatalogLegacyListToggle.IsOn;
        AppServices.Current.Preferences.CatalogTileStyleEnabled = !legacyList;
        if (Application.Current is App app)
        {
            app.MainWindow?.ReloadCatalogTileStyle();
        }

        DeveloperNotice.IsOpen = true;
        DeveloperNotice.Message = legacyList
            ? "软件导航已切换为旧列表模式（调试）。"
            : "软件导航已恢复磁贴样式。";
        DeveloperOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>更新公告是否显示完整版本历史；下次打开更新历史时生效。</summary>
    private void OnFullChangelogToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        var showAll = FullChangelogToggle.IsOn;
        AppServices.Current.Preferences.DeveloperShowFullChangelog = showAll;
        DeveloperNotice.IsOpen = true;
        DeveloperNotice.Message = showAll
            ? "已开启完整更新公告：重新打开更新历史可查看全部版本。"
            : "已关闭完整更新公告：更新历史只显示最近 5 个版本。";
        DeveloperOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>是否显示各主界面底部的操作调试信息。</summary>
    private void OnShowDebugStatusToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        var show = ShowDebugStatusToggle.IsOn;
        AppServices.Current.Preferences.DeveloperShowDebugStatus = show;
        DeveloperNotice.IsOpen = true;
        DeveloperNotice.Message = show
            ? "已开启操作调试信息：各主界面底部将显示状态文本。"
            : "已隐藏操作调试信息：各主界面底部状态文本不再显示。";
        DeveloperOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>是否显示优化功能右上角的优化风格选择与按风格执行按钮。</summary>
    private void OnShowOptimizeStyleToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingUi)
        {
            return;
        }

        var show = ShowOptimizeStyleToggle.IsOn;
        AppServices.Current.Preferences.DeveloperShowOptimizeStyle = show;
        if (Application.Current is App app)
        {
            app.MainWindow?.RefreshOptimizeView();
        }

        DeveloperNotice.IsOpen = true;
        DeveloperNotice.Message = show
            ? "已开启优化风格功能：进入优化功能后可看到优化风格选择与按风格执行。"
            : "已隐藏优化风格功能：优化功能右上角只保留磁贴数量。";
        DeveloperOptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpenCommunityTutorialClick(object sender, RoutedEventArgs e)
    {
        if (_settings?.IsModuleAvailable != true)
        {
            return;
        }

        OpenCommunityTutorialRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>用资源管理器打开应用运行目录（打包/非打包都可用）。</summary>
    private void OnOpenBaseDirectoryClick(object sender, RoutedEventArgs e)
    {
        InfoActionNotice.IsOpen = false;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{AppContext.BaseDirectory}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ShowInfoActionNotice($"无法打开运行目录：{ex.Message}", InfoBarSeverity.Warning);
        }
    }

    /// <summary>
    /// 打开崩溃日志位置：日志文件存在时在资源管理器中选中它，不存在时打开日志所在目录。
    /// 日志路径与 MainWindow / UnpackagedEntryPoint 的写入路径一致：
    /// Path.GetTempPath() 下的 LifeForEasy-crash.log。
    /// </summary>
    private void OnOpenLogLocationClick(object sender, RoutedEventArgs e)
    {
        InfoActionNotice.IsOpen = false;
        try
        {
            var logPath = Path.Combine(Path.GetTempPath(), CrashLogFileName);
            var exists = File.Exists(logPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = exists ? $"/select,\"{logPath}\"" : $"\"{Path.GetTempPath()}\"",
                UseShellExecute = true,
            });

            if (!exists)
            {
                ShowInfoActionNotice("当前还没有崩溃日志文件，已打开日志所在目录。", InfoBarSeverity.Informational);
            }
        }
        catch (Exception ex)
        {
            ShowInfoActionNotice($"无法打开日志位置：{ex.Message}", InfoBarSeverity.Warning);
        }
    }

    private void ShowInfoActionNotice(string message, InfoBarSeverity severity)
    {
        InfoActionNotice.Severity = severity;
        InfoActionNotice.Message = message;
        InfoActionNotice.IsOpen = true;
    }
}
