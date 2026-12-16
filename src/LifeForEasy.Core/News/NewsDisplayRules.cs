namespace LifeForEasy.Core.News;

/// <summary>
/// 新闻展示状态的行为规则。集中在这里，避免 UI 层各处散落判断。
/// </summary>
public static class NewsDisplayRules
{
    /// <summary>该状态下新闻条目是否可点击。</summary>
    public static bool AllowsItemClick(NewsDisplayMode mode)
        => mode != NewsDisplayMode.FloatingPinned;

    /// <summary>该状态下是否应持续拉取更新。三种状态都更新。</summary>
    public static bool ShouldKeepRefreshing(NewsDisplayMode mode)
        => mode is NewsDisplayMode.Embedded
            or NewsDisplayMode.FloatingUnpinned
            or NewsDisplayMode.FloatingPinned;

    /// <summary>该状态下是否为悬浮窗形态。</summary>
    public static bool IsFloating(NewsDisplayMode mode)
        => mode is NewsDisplayMode.FloatingUnpinned or NewsDisplayMode.FloatingPinned;

    /// <summary>该状态下内容是否应呈现半透明锁定外观。</summary>
    public static bool IsContentLocked(NewsDisplayMode mode)
        => mode == NewsDisplayMode.FloatingPinned;

    /// <summary>
    /// 校验状态迁移是否合法。固定态必须先回到未固定才能回到内嵌，
    /// 避免用户误操作直接关掉悬浮窗而丢失锁定位置。
    /// </summary>
    public static bool CanTransition(NewsDisplayMode from, NewsDisplayMode to)
    {
        if (from == to)
        {
            return false;
        }

        return (from, to) switch
        {
            (NewsDisplayMode.Embedded, NewsDisplayMode.FloatingUnpinned) => true,
            (NewsDisplayMode.FloatingUnpinned, NewsDisplayMode.Embedded) => true,
            (NewsDisplayMode.FloatingUnpinned, NewsDisplayMode.FloatingPinned) => true,
            (NewsDisplayMode.FloatingPinned, NewsDisplayMode.FloatingUnpinned) => true,
            _ => false,
        };
    }
}