using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>主题模式。</summary>
public enum AppThemeMode
{
    /// <summary>跟随系统。</summary>
    System = 0,

    /// <summary>浅色。</summary>
    Light = 1,

    /// <summary>深色。</summary>
    Dark = 2,
}

/// <summary>
/// 主题服务。负责在运行期切换浅色/深色/跟随系统。
///
/// 实现要点（曾出错，勿简化）：
///   1. 主题必须设到 ContentDialog 这类独立视觉树上，否则弹窗不跟随；
///   2. 窗口根元素必须自带背景，否则切到深色时窗口露出系统默认灰白底色；
///   3. 切换后要遍历所有已打开窗口，包括悬浮窗。
/// </summary>
public sealed class ThemeService
{
    /// <summary>当前模式。</summary>
    public AppThemeMode Mode { get; private set; } = AppThemeMode.System;

    /// <summary>当前对应的 ElementTheme。</summary>
    public ElementTheme ElementTheme => Mode switch
    {
        AppThemeMode.Light => ElementTheme.Light,
        AppThemeMode.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// <summary>从偏好加载并应用。</summary>
    public void Initialize(UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        Mode = preferences.GetThemeMode();
        Apply();
    }

    /// <summary>设置并持久化。</summary>
    public void SetMode(AppThemeMode mode, UserPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        Mode = mode;
        preferences.SetThemeMode(mode);
        Apply();
    }

    /// <summary>把模式应用到所有已打开的窗口。</summary>
    public void Apply()
    {
        foreach (var window in OpenWindows())
        {
            ApplyTo(window);
        }
    }

    /// <summary>应用到一个窗口。窗口内容根必须是 FrameworkElement。</summary>
    public void ApplyTo(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (window.Content is FrameworkElement root)
        {
            root.RequestedTheme = ElementTheme;
        }
    }

    /// <summary>
    /// 应用到对话框。ContentDialog 挂在窗口的独立视觉树上，
    /// 不会自动继承窗口的 RequestedTheme，必须显式设置。
    /// </summary>
    public void ApplyTo(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        dialog.RequestedTheme = ElementTheme;
    }

    /// <summary>模式显示名。</summary>
    public static string DisplayName(AppThemeMode mode) => mode switch
    {
        AppThemeMode.System => "跟随系统",
        AppThemeMode.Light => "浅色",
        AppThemeMode.Dark => "深色",
        _ => "跟随系统",
    };

    private static IEnumerable<Window> OpenWindows()
    {
        if (App.Current is not App app)
        {
            yield break;
        }

        if (app.MainWindow is { } main)
        {
            yield return main;
        }

        if (app.FloatingWindow is { } floating)
        {
            yield return floating;
        }
    }
}