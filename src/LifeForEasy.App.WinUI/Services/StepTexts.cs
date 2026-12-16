namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 向导步骤文案的内置映射。作用与 <see cref="TweakTexts"/> 相同：
/// 非打包模式下 ResourceLoader 不可用时保证界面显示真实文案而不是资源键名。
/// </summary>
public static class StepTexts
{
    private static readonly Dictionary<string, (string Title, string Description)> Map =
        new(StringComparer.Ordinal)
        {
            ["Appearance"] = (
                "外观与交互",
                "资源管理器的显示方式、文件扩展名等日常高频项。"),
            ["Performance"] = (
                "性能与电源",
                "动画、缩略图与菜单响应速度的取舍。"),
            ["Privacy"] = (
                "隐私与通知",
                "建议内容、提示推送与同步通知的开关。"),
            ["Storage"] = (
                "存储与维护",
                "删除确认与状态栏显示。"),
            ["DeepSystem"] = (
                "深度系统项",
                "需要管理员权限的系统级变更，默认全部不勾选，请逐项确认后再启用。"),
        };

    /// <summary>取步骤标题。未登记时返回分类 Id。</summary>
    public static string Title(string categoryId)
        => Map.TryGetValue(categoryId, out var text) ? text.Title : categoryId;

    /// <summary>取步骤说明。未登记时返回空串。</summary>
    public static string Description(string categoryId)
        => Map.TryGetValue(categoryId, out var text) ? text.Description : string.Empty;

    /// <summary>已登记的分类集合。</summary>
    public static IReadOnlyCollection<string> RegisteredIds => Map.Keys.ToList();
}