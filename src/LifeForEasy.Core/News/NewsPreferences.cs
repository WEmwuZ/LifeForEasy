namespace LifeForEasy.Core.News;

/// <summary>
/// 新闻组件用户偏好。SuppressOpenConfirmation 为历史确认弹窗的兼容字段，
/// 当前点击新闻直接打开原文，界面不再弹出新闻预览或跳转确认弹窗。
/// </summary>
public sealed class NewsPreferences
{
    /// <summary>是否已跳过外部跳转确认弹窗。</summary>
    public bool SuppressOpenConfirmation { get; set; }

    /// <summary>当前展示状态，默认内嵌而非悬浮。</summary>
    public NewsDisplayMode Mode { get; set; } = NewsDisplayMode.Embedded;

    /// <summary>
    /// 尝试切换展示状态。非法迁移直接拒绝并返回 false。
    /// </summary>
    public bool TrySetMode(NewsDisplayMode target)
    {
        if (!NewsDisplayRules.CanTransition(Mode, target))
        {
            return false;
        }

        Mode = target;
        return true;
    }

    /// <summary>
    /// 判断点击新闻时是否还需要弹确认框。
    /// 只有用户勾选"不再提醒"后才免弹窗。
    /// </summary>
    public bool ShouldConfirmExternalOpen() => !SuppressOpenConfirmation;
}
