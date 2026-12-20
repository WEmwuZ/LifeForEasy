namespace LifeForEasy.Core.Tweaks;

/// <summary>优化功能预设的优化风格。</summary>
public enum OptimizeStyle
{
    /// <summary>一键执行全部安全优化项。</summary>
    Simple = 0,

    /// <summary>性能与响应速度相关项。</summary>
    Performance = 1,

    /// <summary>减少动画与后台内容推送，降低资源消耗。</summary>
    Power = 2,

    /// <summary>关闭提示、推荐与同步通知，减少打扰。</summary>
    Quiet = 3,
}

/// <summary>一种优化风格的展示信息与包含的配置项 Id（按执行顺序）。</summary>
public sealed record OptimizeStyleDefinition(
    OptimizeStyle Style,
    string DisplayName,
    string Description,
    IReadOnlyList<string> TweakIds);

/// <summary>
/// 优化风格目录（A0.020-fix2）。
/// 每种风格只是已有声明式配置项的稳定 Id 集合：不新增系统设置项、
/// 不改动配置项本身的注册表绑定；按风格执行复用 TweakEngine 的
/// 批量提权执行与快照回滚，与逐磁贴执行保持同一套安全约束。
/// </summary>
public static class OptimizeStyles
{
    private const string ShowFileExtensions = "Explorer.ShowFileExtensions";
    private const string ShowHiddenFiles = "Explorer.ShowHiddenFiles";
    private const string OpenToThisPc = "Explorer.OpenToThisPc";
    private const string ShowFullPathInTitle = "Explorer.ShowFullPathInTitle";
    private const string DisableTaskbarAnimations = "Performance.DisableTaskbarAnimations";
    private const string EnableThumbnails = "Performance.EnableThumbnails";
    private const string FasterMenuDelay = "Performance.FasterMenuDelay";
    private const string DisableSuggestedContent = "Privacy.DisableSuggestedContent";
    private const string DisableSoftLanding = "Privacy.DisableSoftLanding";
    private const string DisableSyncProviderNotification = "Privacy.DisableSyncProviderNotification";
    private const string ConfirmBeforeDelete = "Storage.ConfirmBeforeDelete";
    private const string ShowStatusBar = "Storage.ShowStatusBar";
    private const string ShortcutMenu = "System.ShortcutMenu";

    /// <summary>简单优化：全部安全项（非深度、非隐藏），一键执行。</summary>
    public static readonly OptimizeStyleDefinition Simple = new(
        OptimizeStyle.Simple,
        "简单优化",
        "一键执行全部安全优化项（不含深度系统项）。",
        [
            ShowFileExtensions,
            ShowHiddenFiles,
            OpenToThisPc,
            ShowFullPathInTitle,
            ShortcutMenu,
            DisableTaskbarAnimations,
            EnableThumbnails,
            FasterMenuDelay,
            DisableSuggestedContent,
            DisableSoftLanding,
            DisableSyncProviderNotification,
            ConfirmBeforeDelete,
            ShowStatusBar,
        ]);

    /// <summary>性能优化：动画、缩略图预览与菜单响应。</summary>
    public static readonly OptimizeStyleDefinition Performance = new(
        OptimizeStyle.Performance,
        "性能优化",
        "关闭任务栏动画、显示缩略图预览并加快菜单弹出，让日常操作更跟手。",
        [
            DisableTaskbarAnimations,
            EnableThumbnails,
            FasterMenuDelay,
        ]);

    /// <summary>功耗优化：减少动画与后台内容推送。</summary>
    public static readonly OptimizeStyleDefinition Power = new(
        OptimizeStyle.Power,
        "功耗优化",
        "减少动画与后台内容推送（建议内容、提示技巧、同步通知），降低不必要的资源消耗。",
        [
            DisableTaskbarAnimations,
            DisableSuggestedContent,
            DisableSoftLanding,
            DisableSyncProviderNotification,
        ]);

    /// <summary>静音优化：关闭提示、推荐与同步通知，减少打扰。</summary>
    public static readonly OptimizeStyleDefinition Quiet = new(
        OptimizeStyle.Quiet,
        "静音优化",
        "关闭建议内容、提示与技巧、同步提供程序通知，让系统通知与弹窗保持安静。",
        [
            DisableSuggestedContent,
            DisableSoftLanding,
            DisableSyncProviderNotification,
        ]);

    /// <summary>全部风格（下拉菜单展示顺序）。</summary>
    public static IReadOnlyList<OptimizeStyleDefinition> All { get; } = [Simple, Performance, Power, Quiet];

    /// <summary>按风格取定义。</summary>
    public static OptimizeStyleDefinition Get(OptimizeStyle style) => style switch
    {
        OptimizeStyle.Simple => Simple,
        OptimizeStyle.Performance => Performance,
        OptimizeStyle.Power => Power,
        OptimizeStyle.Quiet => Quiet,
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, "未知的优化风格"),
    };
}
