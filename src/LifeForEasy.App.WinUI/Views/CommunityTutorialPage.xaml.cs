using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using LifeForEasy.Core.Developer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 社区教程页面（当前不接入主导航，仅作为独立可导航 Page 骨架）。
/// 安全门控：<see cref="OnNavigatedTo"/> 第一步先检查开发者模式；
/// 非开发者模式下只显示不可用提示，不读取数据源、不实例化任何教程数据。
/// 即使被直接 Frame.Navigate 绕过入口，开发者模式关闭时同样不会加载内容。
/// </summary>
public sealed partial class CommunityTutorialPage : Page
{
    private CommunityTutorialSettings? _settings;
    private bool _subscribed;

    /// <summary>无参构造：供 Frame.Navigate(typeof(CommunityTutorialPage)) 使用，取进程内共享状态。</summary>
    public CommunityTutorialPage()
        : this(null)
    {
    }

    /// <summary>可注入状态对象的构造：便于宿主统一使用同一偏好实例，也便于测试直接构造。</summary>
    public CommunityTutorialPage(CommunityTutorialSettings? settings)
    {
        _settings = settings ?? CommunityTutorialPreferences.SharedSettings;
        ViewModel = new CommunityTutorialViewModel(_settings);
        InitializeComponent();
        Subscribe();
    }

    /// <summary>页面展示模型。</summary>
    public CommunityTutorialViewModel ViewModel { get; }

    /// <summary>当前使用的开发者/模块状态对象。</summary>
    public CommunityTutorialSettings Settings => _settings ??= CommunityTutorialPreferences.SharedSettings;

    /// <summary>
    /// 进入页面的第一道门：开发者模式未开启时直接呈现不可用状态并返回，
    /// 不调用 <see cref="CommunityTutorialViewModel.LoadIfAvailable"/>，因此数据源读取次数保持 0。
    /// </summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Subscribe();
        RefreshFromState();
    }

    /// <summary>离开页面时清空已展示的条目，避免缓存页持有内容。</summary>
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Unsubscribe();
        ViewModel.ClearForUnavailable();
        UpdateBars(developerMode: false, moduleEnabled: false, available: false);
    }

    private void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }

        var settings = Settings;
        settings.Changed += OnSettingsChanged;
        _subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _settings?.Changed -= OnSettingsChanged;
        _subscribed = false;
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        RefreshFromState();
    }

    private void RefreshFromState()
    {
        var settings = Settings;
        var developerMode = settings.DeveloperModeEnabled;

        if (!developerMode)
        {
            // 非开发者模式：只清空并显示不可用提示，绝不调用加载。
            ViewModel.ClearForUnavailable();
            UpdateBars(developerMode: false, moduleEnabled: settings.CommunityTutorialModuleEnabled, available: false);
            return;
        }

        ViewModel.LoadIfAvailable();
        UpdateBars(
            developerMode: true,
            moduleEnabled: settings.CommunityTutorialModuleEnabled,
            available: ViewModel.IsAvailable);
    }

    private void UpdateBars(bool developerMode, bool moduleEnabled, bool available)
    {
        if (!developerMode)
        {
            UnavailableBar.IsOpen = true;
            UnavailableBar.Title = "社区教程模块未启用";
            UnavailableBar.Message = "此模块仅在开发者模式下提供。";
            StatusBar.IsOpen = false;
            return;
        }

        if (!moduleEnabled)
        {
            UnavailableBar.IsOpen = true;
            UnavailableBar.Title = "社区教程模块已关闭";
            UnavailableBar.Message = "请在设置的开发者模式区域重新启用模块后再查看。";
            StatusBar.IsOpen = false;
            return;
        }

        UnavailableBar.IsOpen = false;
        StatusBar.Title = available ? "离线预设示例" : "暂无可展示内容";
        StatusBar.Message = available
            ? "以下内容均为预设示例与骨架占位，尚未经过人工核实，不代表正式教程。"
            : "当前没有可展示的预设示例。";
        StatusBar.IsOpen = true;
    }

    private void OnToggleVideoDetailClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: CommunityTutorialItemViewModel item } toggle)
        {
            // ToggleButton 在 Click 之前已经切换了 IsChecked，这里直接同步值，不再手动取反。
            item.IsDetailExpanded = toggle.IsChecked == true;
        }
    }
}
