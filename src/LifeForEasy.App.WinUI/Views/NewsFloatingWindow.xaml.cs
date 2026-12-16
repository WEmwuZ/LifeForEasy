using System.Runtime.InteropServices;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using LifeForEasy.Core.News;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 新闻悬浮窗。负责三态中的两个悬浮形态。
///
/// 固定态的行为（按要求实现）：
///   - 窗口半透明；
///   - 新闻条目锁定，点击无效（用 IsHitTestVisible 禁用点击层，
///     内容仍然可见并持续更新）；
///   - 固定按钮保留可交互，用于解除固定。
///
/// 窗口特性：无边框、置顶、不显示在任务栏、可拖动。
/// </summary>
public sealed partial class NewsFloatingWindow : Window
{
    private const double PinnedOpacity = 0.65;

    public NewsFloatingWindow()
    {
        InitializeComponent();
        Title = "科技资讯";
        ViewModel = AppServices.Current.SharedNews;

        ConfigureWindow();

        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(NewsViewModel.Mode)
                or nameof(NewsViewModel.IsContentLocked))
            {
                ApplyVisualState();
            }
        };

        RootGrid.Loaded += (_, _) =>
        {
            ApplyVisualState();
            EnableDrag();
        };
    }

    /// <summary>共享的新闻展示模型。</summary>
    public NewsViewModel ViewModel { get; }

    /// <summary>
    /// 配置窗口：置顶、无边框、不在任务栏显示、固定尺寸。
    /// </summary>
    private void ConfigureWindow()
    {
        // WinUI 3 的 Window 直接暴露 AppWindow 属性。
        var appWindow = AppWindow;

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = true;
        }

        appWindow.Resize(new SizeInt32(380, 520));

        // 不显示在任务栏与 Alt+Tab 列表。
        var hwnd = Win32Interop.GetWindowFromWindowId(appWindow.Id);
        var exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExToolWindow | WsExNoActivate);
    }

    private AppWindow GetAppWindow() => AppWindow;

    /// <summary>
    /// 按当前状态应用视觉：固定态半透明。
    /// </summary>
    private void ApplyVisualState()
    {
        // 只降低背景层不透明度，文字保持不透明。
        // 对整窗设置 Opacity 会让三级文本对比度掉到 2.96:1，不满足无障碍要求。
        BackgroundLayer.Opacity = ViewModel.IsContentLocked ? PinnedOpacity : 1.0;

        // 让标题栏提示当前处于锁定状态，避免用户误以为卡住。
        TitleText.Text = ViewModel.IsContentLocked ? "科技资讯（已固定）" : "科技资讯";
    }

    /// <summary>启用拖动：按住标题栏移动窗口。</summary>
    private void EnableDrag()
    {
        var appWindow = GetAppWindow();
        if (appWindow is null)
        {
            return;
        }

        TitleBar.PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(TitleBar);
            if (!point.Properties.IsLeftButtonPressed)
            {
                return;
            }

            // 交给系统处理窗口拖动，避免自己算坐标。
            ReleaseCapture();
            SendMessage(
                Win32Interop.GetWindowFromWindowId(appWindow.Id),
                WmNclButtonDown,
                HtCaption,
                IntPtr.Zero);
        };
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        ViewModel.TogglePinned();
        ApplyVisualState();

        // 取消固定后若回到了内嵌态，悬浮窗应关闭。
        if (ViewModel.IsEmbedded)
        {
            Close();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        // 关闭悬浮窗等同收回主界面，需先解除固定。
        if (ViewModel.IsPinned)
        {
            ViewModel.TogglePinned();
        }

        ViewModel.TrySetMode(NewsDisplayMode.Embedded);
        Close();
    }

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        // 固定态下条目锁定，不响应点击。
        if (!ViewModel.AllowsItemClick)
        {
            return;
        }

        if (sender is Button { Tag: NewsItemViewModel item })
        {
            ViewModel.Select(item.Item);
        }
    }

    // ── Win32 互操作：无边框窗口拖动 ──────────────────────────

    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmNclButtonDown = 0x00A1;
    private const int HtCaption = 2;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, IntPtr lParam);
}