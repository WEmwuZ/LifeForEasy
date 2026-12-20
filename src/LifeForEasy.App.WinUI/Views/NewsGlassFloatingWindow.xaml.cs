using System.ComponentModel;
using System.Runtime.InteropServices;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.App.WinUI.ViewModels;
using LifeForEasy.Core.News;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI.ViewManagement;

namespace LifeForEasy.App.WinUI.Views;

/// <summary>
/// 科技资讯悬浮窗（A0.021 重写）。
///
/// 独立窗口与背景：
///   - 顶层无边框窗口，WS_EX_TOOLWINDOW（不进任务栏与 Alt+Tab）；未固定时保留激活与键盘焦点，
///     固定态设置 WS_EX_NOACTIVATE 并拦截 WM_MOUSEACTIVATE 返回 MA_NOACTIVATE，不响应激活/选中；
///   - SystemBackdrop = LowTintAcrylicBackdrop（DesktopAcrylicController，Thin）实时采样并模糊窗口后方的其他应用内容；
///     根元素与内容区透明，不铺任何不透明“预制夜景背景”、光斑、外阴影或描边层，只叠加
///     半透明压暗膜（保证文字可读）。白色窗口外框由 WM_NCCALCSIZE 让客户区占满整窗去掉，
///     并以 DWMWA_BORDER_COLOR=NONE 去掉 DWM 边框；
///     不使用 DWM 外描边、玻璃壳描边、顶部高光条或水平分隔线，圆角只由 DWM 圆角裁切提供；
///   - 关闭系统透明效果或高对比度时移除系统材质并显示实色降级层；高对比度下全部改用系统色。
///
/// 窗口交互：
///   - 未固定时仅标题栏左侧 TitleDragArea 可按住拖动：捕获鼠标指针后按光标屏幕位移调用
///     AppWindow.Move，不使用系统模态移动循环；按钮、资讯卡片与内容区不承担窗口拖动；
///   - 固定按钮切换固定状态（标题「已固定」、锁定横幅、条目不可点击、图钉图标切换）；
///     固定态禁用 TitleDragArea 命中和拖动、禁止缩放/关闭/刷新，点击任意区域不激活窗口，
///     只有固定按钮仍可点击（A0.022-Release）；
///   - 右下角 ResizeGrip（自定义指针拖动区）按住拖动调用 AppWindow.Resize 调整大小，带最小尺寸限制；
///   - 其余行为沿用：无边框置顶、点击条目直接打开原文、固定/取消固定、收回到主界面、刷新、
///     减少动态时隐藏不确定进度条与锁定横幅动画。
/// </summary>
public sealed partial class NewsGlassFloatingWindow : Window
{
    private const double LogicalWidth = 500;
    private const double LogicalHeight = 620;
    private const double MinLogicalWidth = 360;
    private const double MinLogicalHeight = 420;
    private const double HeaderMinHeight = 44;
    private const double HeaderPinnedMinHeight = 30;
    private const double PinButtonSize = 44;
    private const double PinButtonPinnedSize = 30;
    private const double PinIconSize = 18;
    private const double PinIconPinnedSize = 13;

    // Win32 互操作常量。
    private const int GwlExStyle = -20;
    private const int GwlWndProc = -4;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExAppWindow = 0x00040000;
    private const uint WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const uint WmNcCalcSize = 0x0083;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;
    private const int DwmwaColorNone = unchecked((int)0xFFFFFFFE);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);

    private UISettings? _uiSettings;
    private AccessibilitySettings? _accessibilitySettings;
    private bool _advancedEffectsEnabled = true;
    private bool _animationsEnabled = true;
    private bool _highContrast;
    private bool _hasLoaded;
    private bool _isClosed;
    private bool _lastPinnedState;
    private Visual? _lockBannerVisual;
    private WndProcDelegate? _wndProcDelegate;
    private IntPtr _originalWndProc;
    private bool _isTitleDragging;
    private uint _titleDragPointerId;
    private NativePoint _titleDragStartCursor;
    private PointInt32 _titleDragStartWindowPosition;
    private bool _isResizing;
    private uint _resizePointerId;
    private NativePoint _resizeStartCursor;
    private SizeInt32 _resizeStartSize;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public NewsGlassFloatingWindow()
    {
        // 先取共享模型再 InitializeComponent，保证 x:Bind 首次求值时 ViewModel 已就绪。
        ViewModel = AppServices.Current.SharedNews;
        InitializeComponent();
        Title = NewsGlassWindowRules.BaseTitle;

        ConfigureWindow();
        LoadSystemSettings();
        ApplyBackdropMode();
        TitleDragArea.PointerPressed += OnTitleDragAreaPointerPressed;
        TitleDragArea.PointerMoved += OnTitleDragAreaPointerMoved;
        TitleDragArea.PointerReleased += OnTitleDragAreaPointerReleased;
        TitleDragArea.PointerCanceled += OnTitleDragAreaPointerCanceled;
        TitleDragArea.PointerCaptureLost += OnTitleDragAreaPointerCaptureLost;
        ResizeGrip.PointerPressed += OnResizeGripPointerPressed;
        ResizeGrip.PointerMoved += OnResizeGripPointerMoved;
        ResizeGrip.PointerReleased += OnResizeGripPointerReleased;
        ResizeGrip.PointerCanceled += OnResizeGripPointerCanceled;
        ResizeGrip.PointerCaptureLost += OnResizeGripPointerCaptureLost;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        RootGrid.Loaded += OnRootLoaded;
        Closed += OnWindowClosed;
    }

    /// <summary>共享的新闻展示模型（与内嵌页共用同一个实例）。</summary>
    public NewsViewModel ViewModel { get; }

    // ── 窗口配置 ──────────────────────────────────────────────

    private void ConfigureWindow()
    {
        var appWindow = AppWindow;

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            // 关闭原生可缩放：WS_THICKFRAME 会让 DWM 在窗口顶边画出白色非客户区带并留出透明边框。
            // 大小调整完全由右下角 ResizeGrip（自定义指针拖动区）调用 AppWindow.Resize 完成。
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }

        var hwnd = Win32Interop.GetWindowFromWindowId(appWindow.Id);
        ApplyToolWindowStyle(hwnd);
        ApplyWindowChrome(hwnd);
        InstallNcCalcSizeHook(hwnd);
        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        SizeAndPosition(appWindow, hwnd);
        EnsureTopmost(hwnd);
    }

    /// <summary>
    /// 双重保证置顶：除 OverlappedPresenter.IsAlwaysOnTop 外，直接设置 HWND_TOPMOST。
    /// 不移动、不改尺寸、不抢焦点（SWP_NOACTIVATE），仅重申窗口的置顶属性。
    /// </summary>
    private void EnsureTopmost(IntPtr hwnd)
    {
        if (_isClosed || hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }

    private void EnsureTopmost()
    {
        if (_isClosed)
        {
            return;
        }

        EnsureTopmost(Win32Interop.GetWindowFromWindowId(AppWindow.Id));
    }

    private static void ApplyToolWindowStyle(IntPtr hwnd)
    {
        var exStyle = GetWindowLong(hwnd, GwlExStyle);

        // 初始只保留 WS_EX_TOOLWINDOW 来隐藏任务栏与 Alt+Tab 条目；
        // 未固定不设置 WS_EX_NOACTIVATE；固定态由 ApplyActivationPolicy 设置，
        // 使窗口不响应点击激活/选中，只有固定按钮可交互。
        var newStyle = (exStyle | WsExToolWindow) & ~WsExNoActivate & ~WsExAppWindow;
        if (newStyle != exStyle)
        {
            SetWindowLong(hwnd, GwlExStyle, newStyle);
        }
    }

    /// <summary>
    /// 子类化窗口过程以拦截 WM_NCCALCSIZE：客户区直接等于整个窗口矩形，
    /// WinUI 重新加回的 WS_EX_WINDOWEDGE 3px 非客户区边框（顶/左白线、右/下灰阴影）不再绘制。
    /// 只在尚未安装时安装；其余消息原样转发给 WinUI 的窗口过程。
    /// </summary>
    private void InstallNcCalcSizeHook(IntPtr hwnd)
    {
        if (_wndProcDelegate is not null || hwnd == IntPtr.Zero)
        {
            return;
        }

        var hook = new WndProcDelegate(WndProcHook);
        var hookPtr = Marshal.GetFunctionPointerForDelegate(hook);
        var previous = SetWindowLongPtr(hwnd, GwlWndProc, hookPtr);
        if (previous == IntPtr.Zero)
        {
            return;
        }

        _wndProcDelegate = hook;
        _originalWndProc = previous;
    }

    private void EnsureNcCalcSizeHook(IntPtr hwnd)
    {
        if (_isClosed || _wndProcDelegate is null || hwnd == IntPtr.Zero)
        {
            return;
        }

        var expected = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);
        if (GetWindowLongPtr(hwnd, GwlWndProc) != expected)
        {
            // WinUI 在显示阶段替换过窗口过程时，重新挂到新的原过程上。
            _wndProcDelegate = null;
            _originalWndProc = IntPtr.Zero;
            InstallNcCalcSizeHook(hwnd);
        }
    }

    private IntPtr WndProcHook(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        // 固定态：点击任意区域都不激活/选中窗口；返回 MA_NOACTIVATE 不会吞掉鼠标消息，
        // 因此固定按钮仍能收到点击并解除固定。
        if (msg == WmMouseActivate && ViewModel.IsPinned)
        {
            return new IntPtr(MaNoActivate);
        }

        if (msg == WmNcCalcSize && wParam != IntPtr.Zero)
        {
            // wParam=TRUE 时 lParam 是 NCCALCSIZE_PARAMS；保持 rgrc[0] 为窗口矩形并返回 0，
            // 系统即把整个窗口矩形作为客户区，不再绘制经典的 3px 非客户区边框。
            return IntPtr.Zero;
        }

        return CallWindowProc(_originalWndProc, hWnd, msg, wParam, lParam);
    }

    /// <summary>
    /// 窗口外框：只要 DWM 圆角，不要系统主题给无边框窗口补的 1px 白色描边。
    /// DWMWA_BORDER_COLOR（34）仅 Windows 11 22000+ 支持；旧系统调用失败可忽略。
    /// </summary>
    private static void ApplyWindowChrome(IntPtr hwnd)
    {
        var corner = DwmwcpRound;
        DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));

        var noBorder = DwmwaColorNone;
        DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref noBorder, sizeof(int));
    }

    private static void SizeAndPosition(AppWindow appWindow, IntPtr hwnd)
    {
        var scale = GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0)
        {
            scale = 1.0;
        }

        var width = (int)Math.Round(LogicalWidth * scale);
        var height = (int)Math.Round(LogicalHeight * scale);
        appWindow.Resize(new SizeInt32(width, height));

        try
        {
            var work = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            if (work.Width >= width && work.Height >= height)
            {
                var margin = (int)Math.Round(24 * scale);
                var x = work.X + work.Width - width - margin;
                var y = work.Y + (work.Height - height) / 2;
                appWindow.Move(new PointInt32(x, y));
            }
        }
        catch (Exception)
        {
            // 取不到显示器信息时由系统决定初始位置。
        }
    }

    // ── 系统设置（减少动态 / 减少透明度 / 高对比度） ──────────

    private void LoadSystemSettings()
    {
        try
        {
            _uiSettings = new UISettings();
            _animationsEnabled = _uiSettings.AnimationsEnabled;
            _advancedEffectsEnabled = _uiSettings.AdvancedEffectsEnabled;

            // AnimationsEnabledChanged 事件仅在 Windows 10 2004（19041）及以上提供；
            // 低版本系统仍可读取当前值，只是不随系统设置变化实时刷新。
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                _uiSettings.AnimationsEnabledChanged += OnUiSettingsChanged;
            }

            _uiSettings.AdvancedEffectsEnabledChanged += OnUiSettingsChanged;
        }
        catch (Exception)
        {
            // 系统设置 API 不可用不应阻止窗口显示：按「全开」处理。
            _uiSettings = null;
            _animationsEnabled = true;
            _advancedEffectsEnabled = true;
        }

        try
        {
            _accessibilitySettings = new AccessibilitySettings();
            _highContrast = _accessibilitySettings.HighContrast;
            _accessibilitySettings.HighContrastChanged += OnAccessibilityChanged;
        }
        catch (Exception)
        {
            _accessibilitySettings = null;
            _highContrast = false;
        }
    }

    private void OnUiSettingsChanged(UISettings sender, object args) => RunOnUiThread(RefreshSystemEffects);

    private void OnAccessibilityChanged(AccessibilitySettings sender, object args) => RunOnUiThread(RefreshSystemEffects);

    private void RunOnUiThread(Action action)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            action();
        }
        else
        {
            DispatcherQueue.TryEnqueue(() => action());
        }
    }

    private void RefreshSystemEffects()
    {
        if (_isClosed)
        {
            return;
        }

        try
        {
            if (_uiSettings is not null)
            {
                _animationsEnabled = _uiSettings.AnimationsEnabled;
                _advancedEffectsEnabled = _uiSettings.AdvancedEffectsEnabled;
            }

            if (_accessibilitySettings is not null)
            {
                _highContrast = _accessibilitySettings.HighContrast;
            }
        }
        catch (Exception)
        {
            // 单次读取失败沿用上一次的值。
        }

        ApplyBackdropMode();
        UpdateRefreshPresentation();

        if (!_animationsEnabled)
        {
            StopLockBannerAnimation();
        }
    }

    /// <summary>
    /// 应用系统磨砂材质（DesktopAcrylicBackdrop，真实模糊窗口后方的其他应用内容）或实色降级。
    /// 透明压暗膜只在系统材质可用时显示，保证文字可读同时透出背景。
    /// </summary>
    private void ApplyBackdropMode()
    {
        var useBackdrop = NewsGlassWindowRules.ShouldUseSystemBackdrop(_advancedEffectsEnabled, _highContrast);

        if (useBackdrop)
        {
            try
            {
                if (SystemBackdrop is null)
                {
                    SystemBackdrop = new LowTintAcrylicBackdrop();
                }

                TranslucencyFallbackLayer.Visibility = Visibility.Collapsed;
                GlassTintLayer.Visibility = Visibility.Visible;
                return;
            }
            catch (Exception)
            {
                // 系统磨砂在不受支持的环境中初始化失败时走实色降级。
                SystemBackdrop = null;
            }
        }

        if (SystemBackdrop is not null)
        {
            SystemBackdrop = null;
        }

        GlassTintLayer.Visibility = Visibility.Collapsed;
        TranslucencyFallbackLayer.Visibility = Visibility.Visible;
    }

    private void UpdateRefreshPresentation()
    {
        var showProgress = NewsGlassWindowRules.ShouldShowRefreshProgress(ViewModel.IsRefreshing, _animationsEnabled);

        // 不确定进度条是持续动画；减少动态时只保留按钮禁用与「刷新中…」文案。
        RefreshProgress.IsIndeterminate = showProgress;
        RefreshProgress.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── 生命周期与交互 ────────────────────────────────────────

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        _hasLoaded = true;
        _lastPinnedState = ViewModel.IsPinned;
        ApplyPinnedChrome(ViewModel.IsPinned);
        ApplyDebugStatusVisibility();
        EnsureNcCalcSizeHook(Win32Interop.GetWindowFromWindowId(AppWindow.Id));
        RefreshSystemEffects();
        UpdateRefreshPresentation();
        EnsureTopmost();
    }

    /// <summary>底部操作调试文本默认隐藏，仅开发者开启“显示操作调试信息”后可见。</summary>
    public void ApplyDebugStatusVisibility()
    {
        DebugStatusText.Visibility = AppServices.Current.Preferences.DeveloperShowDebugStatus
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        if (e.PropertyName is nameof(NewsViewModel.Mode)
            or nameof(NewsViewModel.IsContentLocked)
            or nameof(NewsViewModel.IsPinned))
        {
            ApplyVisualState();
        }
        else if (e.PropertyName is nameof(NewsViewModel.IsRefreshing))
        {
            UpdateRefreshPresentation();
        }
    }

    /// <summary>
    /// 固定态外观（标题「已固定」、锁定徽章与横幅、取消固定文案、条目禁用）由绑定自动更新；
    /// 这里只负责在状态切换时给一次轻微淡入反馈，且遵守减少动态设置。
    /// </summary>
    private void ApplyVisualState()
    {
        Title = NewsGlassWindowRules.Title(ViewModel.Mode);

        var pinned = ViewModel.IsPinned;
        var changed = pinned != _lastPinnedState;
        _lastPinnedState = pinned;
        ApplyPinnedChrome(pinned);

        if (!pinned)
        {
            StopLockBannerAnimation();
            return;
        }

        if (changed && _hasLoaded && _animationsEnabled)
        {
            PlayLockBannerEntrance();
        }
    }

    /// <summary>
    /// 固定态紧凑外观：除固定按钮外，关闭、刷新等按钮全部隐藏且不可点击；
    /// 右下角缩放手柄隐藏，同时缩小固定按钮、图钉图标与标题栏高度，减少遮挡。
    /// 取消固定后恢复全部按钮、原始尺寸与字体。
    /// </summary>
    private void ApplyPinnedChrome(bool pinned)
    {
        CloseButton.Visibility = pinned ? Visibility.Collapsed : Visibility.Visible;
        RefreshButton.Visibility = pinned ? Visibility.Collapsed : Visibility.Visible;
        ResizeGrip.Visibility = pinned ? Visibility.Collapsed : Visibility.Visible;

        var buttonSize = pinned ? PinButtonPinnedSize : PinButtonSize;
        PinButton.Width = buttonSize;
        PinButton.Height = buttonSize;
        PinButton.MinWidth = buttonSize;
        PinButton.MinHeight = buttonSize;
        PinButton.CornerRadius = new CornerRadius(buttonSize / 2);

        var iconSize = pinned ? PinIconPinnedSize : PinIconSize;
        PinIconHost.Width = iconSize;
        PinIconHost.Height = iconSize;
        TitleDragArea.MinHeight = pinned ? HeaderPinnedMinHeight : HeaderMinHeight;

        TitleText.FontSize = pinned ? 11 : 12;
        FreshnessText.FontSize = pinned ? 9 : 10;
        LayoutRoot.Padding = pinned
            ? new Thickness(12, 6, 12, 14)
            : new Thickness(16, 10, 16, 24);

        // 固定态不让标题栏接收指针（不显示拖动提示、不启动拖动），并关闭点击激活/选中。
        TitleDragArea.IsHitTestVisible = !pinned;
        ApplyActivationPolicy(pinned);

        if (pinned && _isTitleDragging)
        {
            EndTitleDrag();
        }

        if (pinned && _isResizing)
        {
            EndResizeGripDrag();
        }
    }

    /// <summary>
    /// 固定态禁止窗口被点击激活/选中：设置 WS_EX_NOACTIVATE。
    /// 取消固定后移除该样式并保留 WS_EX_TOOLWINDOW。
    /// </summary>
    private void ApplyActivationPolicy(bool pinned)
    {
        if (_isClosed)
        {
            return;
        }

        try
        {
            var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var style = GetWindowLong(hwnd, GwlExStyle);
            var newStyle = (style | WsExToolWindow) & ~WsExAppWindow;
            newStyle = pinned
                ? (newStyle | WsExNoActivate)
                : (newStyle & ~WsExNoActivate);
            if (newStyle != style)
            {
                SetWindowLong(hwnd, GwlExStyle, newStyle);
            }
        }
        catch (Exception)
        {
            // 窗口尚未就绪或正在关闭时忽略。
        }
    }

    private void PlayLockBannerEntrance()
    {
        var visual = EnsureLockBannerVisual();
        if (visual is null)
        {
            return;
        }

        // 样板过渡：500ms cubic-bezier(0.16, 1, 0.3, 1)。
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(
            new System.Numerics.Vector2(0.16f, 1.0f),
            new System.Numerics.Vector2(0.3f, 1.0f));
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0f, 0.3f);
        animation.InsertKeyFrame(1f, 1f, easing);
        animation.Duration = TimeSpan.FromMilliseconds(500);
        visual.Opacity = 0.3f;
        visual.StartAnimation("Opacity", animation);
    }

    private Visual? EnsureLockBannerVisual()
    {
        try
        {
            _lockBannerVisual ??= ElementCompositionPreview.GetElementVisual(LockBanner);
            return _lockBannerVisual;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void StopLockBannerAnimation()
    {
        if (_lockBannerVisual is not null)
        {
            _lockBannerVisual.StopAnimation("Opacity");
            _lockBannerVisual.Opacity = 1f;
        }

        // 同时复位 XAML Opacity，确保任何情况下横幅都完整可见。
        LockBanner.Opacity = 1.0;
    }

    /// <summary>
    /// 仅标题栏左键拖动：捕获指针后按光标屏幕坐标位移移动窗口（不走系统模态移动循环，
    /// 避免点击标题栏不移动后残留抓取状态）。按钮、卡片、滚动条不参与拖动。
    /// </summary>
    private void OnTitleDragAreaPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_isClosed || ViewModel.IsPinned)
        {
            return;
        }

        var point = e.GetCurrentPoint(TitleDragArea);
        if (!point.Properties.IsLeftButtonPressed || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return;
        }

        try
        {
            Activate();
        }
        catch (Exception)
        {
            // 激活失败仍可尝试拖动。
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        _isTitleDragging = true;
        _titleDragPointerId = e.Pointer.PointerId;
        _titleDragStartCursor = cursor;
        _titleDragStartWindowPosition = AppWindow.Position;
        TitleDragArea.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnTitleDragAreaPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_isClosed || ViewModel.IsPinned || !_isTitleDragging || e.Pointer.PointerId != _titleDragPointerId)
        {
            return;
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        var dx = cursor.X - _titleDragStartCursor.X;
        var dy = cursor.Y - _titleDragStartCursor.Y;
        if (dx == 0 && dy == 0)
        {
            return;
        }

        AppWindow.Move(new PointInt32(
            _titleDragStartWindowPosition.X + dx,
            _titleDragStartWindowPosition.Y + dy));
        e.Handled = true;
    }

    private void OnTitleDragAreaPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isTitleDragging || e.Pointer.PointerId != _titleDragPointerId)
        {
            return;
        }

        EndTitleDrag();
        e.Handled = true;
    }

    private void OnTitleDragAreaPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _titleDragPointerId)
        {
            return;
        }

        EndTitleDrag();
        e.Handled = true;
    }

    private void OnTitleDragAreaPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _isTitleDragging = false;
    }

    private void EndTitleDrag()
    {
        _isTitleDragging = false;
        try
        {
            TitleDragArea.ReleasePointerCaptures();
        }
        catch (Exception)
        {
            // 捕获已释放时忽略。
        }
    }

    /// <summary>
    /// 右下角 ResizeGrip 拖动缩放：捕获指针后按光标屏幕坐标相对按下点的位移计算目标
    /// 物理像素尺寸，限制最小逻辑尺寸（按当前 DPI 换算）与当前显示器工作区，再调用 AppWindow.Resize。
    /// </summary>
    private void OnResizeGripPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_isClosed || ViewModel.IsPinned)
        {
            return;
        }

        var point = e.GetCurrentPoint(ResizeGrip);
        if (!point.Properties.IsLeftButtonPressed || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse)
        {
            return;
        }

        try
        {
            Activate();
        }
        catch (Exception)
        {
            // 激活失败仍可尝试缩放。
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        _isResizing = true;
        _resizePointerId = e.Pointer.PointerId;
        _resizeStartCursor = cursor;
        _resizeStartSize = AppWindow.Size;
        ResizeGrip.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnResizeGripPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_isClosed || ViewModel.IsPinned || !_isResizing || e.Pointer.PointerId != _resizePointerId)
        {
            return;
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        try
        {
            var appWindow = AppWindow;
            var hwnd = Win32Interop.GetWindowFromWindowId(appWindow.Id);
            var scale = GetDpiForWindow(hwnd) / 96.0;
            if (scale <= 0)
            {
                scale = 1.0;
            }

            var dx = cursor.X - _resizeStartCursor.X;
            var dy = cursor.Y - _resizeStartCursor.Y;
            var width = _resizeStartSize.Width + dx;
            var height = _resizeStartSize.Height + dy;
            var minWidth = (int)Math.Round(MinLogicalWidth * scale);
            var minHeight = (int)Math.Round(MinLogicalHeight * scale);
            width = Math.Max(width, minWidth);
            height = Math.Max(height, minHeight);

            try
            {
                var work = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
                width = Math.Min(width, Math.Max(minWidth, work.Width));
                height = Math.Min(height, Math.Max(minHeight, work.Height));
            }
            catch (Exception)
            {
                // 取不到工作区时只按最小值限制，交给系统处理。
            }

            var current = appWindow.Size;
            if (width != current.Width || height != current.Height)
            {
                appWindow.Resize(new SizeInt32(width, height));
            }

            e.Handled = true;
        }
        catch (Exception)
        {
            // 缩放过程中的临时失败不打断窗口，保持当前尺寸。
        }
    }

    private void OnResizeGripPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizing || e.Pointer.PointerId != _resizePointerId)
        {
            return;
        }

        EndResizeGripDrag();
        e.Handled = true;
    }

    private void OnResizeGripPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerId != _resizePointerId)
        {
            return;
        }

        EndResizeGripDrag();
        e.Handled = true;
    }

    private void OnResizeGripPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _isResizing = false;
    }

    private void EndResizeGripDrag()
    {
        _isResizing = false;
        try
        {
            ResizeGrip.ReleasePointerCaptures();
        }
        catch (Exception)
        {
            // 捕获已释放时忽略。
        }
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        ViewModel.TogglePinned();

        // 取消固定后若回到了内嵌态，悬浮窗应关闭。
        if (!NewsGlassWindowRules.ShouldKeepWindowOpen(ViewModel.Mode))
        {
            Close();
            return;
        }

        // 从固定态取消后恢复窗口激活/拖动能力（固定态中点击不会激活窗口）。
        if (!ViewModel.IsPinned)
        {
            try
            {
                Activate();
            }
            catch (Exception)
            {
                // 激活失败不影响取消固定状态。
            }
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsPinned)
        {
            return;
        }

        // 关闭悬浮窗等同收回主界面。
        ViewModel.TrySetMode(NewsDisplayMode.Embedded);
        Close();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsPinned)
        {
            return;
        }

        await ViewModel.RefreshAsync();
    }

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        // 固定态下条目锁定，不响应点击（双保险：按钮已禁用且移出 Tab 顺序）。
        if (!ViewModel.AllowsItemClick)
        {
            return;
        }

        if (sender is not Button { Tag: NewsItemViewModel item })
        {
            return;
        }

        item.OpenOriginal();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        StopLockBannerAnimation();

        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        RootGrid.Loaded -= OnRootLoaded;
        TitleDragArea.PointerPressed -= OnTitleDragAreaPointerPressed;
        TitleDragArea.PointerMoved -= OnTitleDragAreaPointerMoved;
        TitleDragArea.PointerReleased -= OnTitleDragAreaPointerReleased;
        TitleDragArea.PointerCanceled -= OnTitleDragAreaPointerCanceled;
        TitleDragArea.PointerCaptureLost -= OnTitleDragAreaPointerCaptureLost;
        _isTitleDragging = false;
        ResizeGrip.PointerPressed -= OnResizeGripPointerPressed;
        ResizeGrip.PointerMoved -= OnResizeGripPointerMoved;
        ResizeGrip.PointerReleased -= OnResizeGripPointerReleased;
        ResizeGrip.PointerCanceled -= OnResizeGripPointerCanceled;
        ResizeGrip.PointerCaptureLost -= OnResizeGripPointerCaptureLost;
        _isResizing = false;
        _lockBannerVisual = null;

        try
        {
            if (_uiSettings is not null)
            {
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                {
                    _uiSettings.AnimationsEnabledChanged -= OnUiSettingsChanged;
                }

                _uiSettings.AdvancedEffectsEnabledChanged -= OnUiSettingsChanged;
            }

            if (_accessibilitySettings is not null)
            {
                _accessibilitySettings.HighContrastChanged -= OnAccessibilityChanged;
            }
        }
        catch (Exception)
        {
            // 关闭阶段取消系统事件订阅失败不影响窗口销毁。
        }

        _uiSettings = null;
        _accessibilitySettings = null;

        // 恢复原始窗口过程并保持委托存活到关闭完成。
        if (_originalWndProc != IntPtr.Zero)
        {
            try
            {
                SetWindowLongPtr(Win32Interop.GetWindowFromWindowId(AppWindow.Id), GwlWndProc, _originalWndProc);
            }
            catch (Exception)
            {
                // 句柄已销毁时恢复失败无影响。
            }

            _originalWndProc = IntPtr.Zero;
            _wndProcDelegate = null;
        }
    }

    // ── Win32 互操作 ─────────────────────────────────────────

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
}

/// <summary>
/// 低着色实时磨砂背景：包装 WinAppSDK 的 <see cref="DesktopAcrylicController"/>（Thin 样式），
/// 使用很低的 TintOpacity / LuminosityOpacity，让窗口后方其他应用内容清晰透出并被系统模糊。
/// 不支持桌面亚克力的系统由 FallbackColor 提供深色实底。
/// </summary>
internal sealed class LowTintAcrylicBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _configuration;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        try
        {
            _configuration = new SystemBackdropConfiguration
            {
                IsInputActive = true,
                Theme = SystemBackdropTheme.Dark,
            };
            _controller = new DesktopAcrylicController
            {
                TintColor = Windows.UI.Color.FromArgb(255, 11, 18, 34),
                TintOpacity = 0.05f,
                LuminosityOpacity = 0.05f,
                FallbackColor = Windows.UI.Color.FromArgb(255, 6, 10, 19),
                Kind = DesktopAcrylicKind.Thin,
            };
            _controller.SetSystemBackdropConfiguration(_configuration);
            _controller.AddSystemBackdropTarget(connectedTarget);
        }
        catch (Exception)
        {
            // 控制器不可用时释放，窗口侧会按 FallbackColor/实色降级层继续显示。
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        try
        {
            if (_controller is not null)
            {
                _controller.RemoveSystemBackdropTarget(disconnectedTarget);
                _controller.Dispose();
            }
        }
        catch (Exception)
        {
            // 释放失败不影响窗口销毁。
        }

        _controller = null;
        _configuration = null;
        base.OnTargetDisconnected(disconnectedTarget);
    }
}
