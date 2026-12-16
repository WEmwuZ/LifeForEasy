namespace LifeForEasy.Core.News;

/// <summary>
/// 新闻组件的三种展示状态。
/// Embedded 是默认状态（主界面内嵌资讯区），不是悬浮窗。
/// </summary>
public enum NewsDisplayMode
{
    /// <summary>内嵌在主界面，新闻条目可点击。</summary>
    Embedded = 0,

    /// <summary>悬浮窗、未固定，新闻条目可点击。</summary>
    FloatingUnpinned = 1,

    /// <summary>悬浮窗、已固定：半透明、新闻锁定不可点，但持续更新。</summary>
    FloatingPinned = 2,
}