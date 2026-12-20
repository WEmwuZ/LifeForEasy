namespace LifeForEasy.Core.News;

/// <summary>
/// 玻璃资讯悬浮窗的纯展示规则：标题、锁定态文案、刷新态与降级决策。
///
/// 这些规则不依赖 XAML 或系统 API，便于确定性测试；
/// 窗口代码只负责把结果接到控件上。
/// </summary>
public static class NewsGlassWindowRules
{
    /// <summary>窗口基础标题。</summary>
    public const string BaseTitle = "科技资讯";

    /// <summary>标题栏文案：固定态标注「已固定」。</summary>
    public static string Title(NewsDisplayMode mode)
        => NewsDisplayRules.IsContentLocked(mode)
            ? "科技资讯 · 已固定"
            : BaseTitle;

    /// <summary>固定态锁定徽章文案；非固定态为空。</summary>
    public static string LockBadgeText(NewsDisplayMode mode)
        => NewsDisplayRules.IsContentLocked(mode) ? "已锁定" : string.Empty;

    /// <summary>固定态锁定横幅的说明；非固定态为空。</summary>
    public static string LockHintText(NewsDisplayMode mode)
        => NewsDisplayRules.IsContentLocked(mode)
            ? "仅固定按钮可操作；窗口不可拖动或选中，资讯仍会实时更新。"
            : string.Empty;

    /// <summary>固定按钮的辅助提示，说明点击后的动作。</summary>
    public static string PinToolTipText(NewsDisplayMode mode)
        => NewsDisplayRules.IsContentLocked(mode)
            ? "解除固定，恢复条目点击"
            : "固定悬浮窗，锁定条目点击";

    /// <summary>
    /// 固定按钮的图钉图标状态：固定态显示实心香槟金图钉，
    /// 未固定态显示描边图钉。两者互斥，保证任意时刻只有一个图标可见。
    /// </summary>
    public static bool ShowPinnedPinIcon(bool isPinned) => isPinned;

    /// <summary>未固定态显示描边图钉（与 <see cref="ShowPinnedPinIcon"/> 互补）。</summary>
    public static bool ShowUnpinnedPinIcon(bool isPinned) => !isPinned;

    /// <summary>刷新期间禁用刷新按钮，避免重复触发。</summary>
    public static bool CanRefresh(bool isRefreshing) => !isRefreshing;

    /// <summary>刷新按钮文案：刷新期间显示进行中文案。</summary>
    public static string RefreshButtonText(bool isRefreshing)
        => isRefreshing ? "刷新中…" : "刷新";

    /// <summary>刷新按钮的辅助提示。</summary>
    public static string RefreshToolTipText(bool isRefreshing)
        => isRefreshing ? "正在刷新资讯，请稍候" : "重新获取科技资讯";

    /// <summary>
    /// 不确定进度条是持续动画：系统要求减少动态时隐藏它，
    /// 仍由按钮禁用与「刷新中…」文案提供反馈。
    /// </summary>
    public static bool ShouldShowRefreshProgress(bool isRefreshing, bool animationsEnabled)
        => isRefreshing && animationsEnabled;

    /// <summary>
    /// 是否启用系统背景材质（真模糊）。系统关闭「透明效果」或处于高对比度时，
    /// 降级为实色背景。
    /// </summary>
    public static bool ShouldUseSystemBackdrop(bool advancedEffectsEnabled, bool highContrast)
        => advancedEffectsEnabled && !highContrast;

    /// <summary>状态变化后悬浮窗是否应继续存在（变回内嵌则关闭）。</summary>
    public static bool ShouldKeepWindowOpen(NewsDisplayMode mode)
        => NewsDisplayRules.IsFloating(mode);
}
