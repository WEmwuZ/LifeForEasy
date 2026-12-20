using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 显卡引导页面。按硬件自动匹配厂商内容，并展示驱动与厂商软件诊断。
///
/// 生命周期约定：
///   - 页面使用 NavigationCacheMode=Required，Frame 会复用同一个实例；
///     Loaded 在每次进入时都会触发，由 ViewModel 的单飞任务保证不会并发重复采集；
///   - 首次进入且尚未处理管理员许可时，弹出与硬件信息页一致的 HardwareAdminConsentDialog：
///     允许 → UAC 管理员只读采集；不允许 / UAC 未通过 → 有限模式提示并回退普通权限读取；
///   - 打开官方链接统一走 SystemUriLauncher，不在页面里直接 Process.Start。
/// </summary>
public sealed partial class GpuGuidePage : Page
{
    public GpuGuidePage()
    {
        ViewModel = new GpuGuideViewModel();
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>页面展示模型。</summary>
    public GpuGuideViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // 从设置页重新开启许可并返回本页时，刷新一次状态。
        ViewModel.RefreshFromPreferences();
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
        try
        {
            await ViewModel.EnsureLoadedAsync(ShowAdminConsentAsync);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"显卡引导页加载异常：{ex}");
        }
    }

    /// <summary>
    /// 首次进入显卡引导页时申请管理员权限许可（与硬件信息页同一弹窗与文案）：
    /// 返回 true 表示用户点「允许」（同意弹出 UAC）；false 表示不允许或关闭。
    /// ContentDialog 必须在 XamlRoot 非 null 时构造，主题通过 Theme.ApplyTo 显式应用。
    /// </summary>
    private async Task<bool> ShowAdminConsentAsync()
    {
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

    private void OnOpenUrlClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url } && !string.IsNullOrWhiteSpace(url))
        {
            ViewModel.OpenUrl(url);
        }
    }

    private void OnOpenOfficialClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GuideEntryViewModel entry })
        {
            entry.OpenOfficial();
        }
    }

    private void OnOpenSecondaryClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GuideEntryViewModel entry })
        {
            entry.OpenSecondary();
        }
    }
}
