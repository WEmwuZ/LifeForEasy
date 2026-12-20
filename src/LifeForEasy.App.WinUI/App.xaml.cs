using Microsoft.UI.Xaml;

namespace LifeForEasy.App.WinUI;

/// <summary>应用对象。负责创建主窗口。</summary>
public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 加载并应用主题偏好。
        // 资讯刷新由 MainWindow.ApplyModuleVisibility 按“科技资讯”模块开关启动/停止，
        // 关闭模块时不会发起 RSS 定时请求。
        Services.AppServices.Current.Theme.Initialize(Services.AppServices.Current.Preferences);

        var mainWindow = new MainWindow();
        _window = mainWindow;
        mainWindow.Activate();
    }

    /// <summary>主窗口引用，供设置页刷新导航可见性。</summary>
    public MainWindow? MainWindow => _window as MainWindow;

    /// <summary>按当前模块开关刷新导航。</summary>
    public void RefreshModuleVisibility() => MainWindow?.ApplyModuleVisibility();

    /// <summary>当前打开的悬浮窗，供主题切换时同步。</summary>
    public Views.NewsGlassFloatingWindow? FloatingWindow => MainWindow?.FloatingNewsWindow;
}
