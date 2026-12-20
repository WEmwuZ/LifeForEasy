namespace LifeForEasy.Core.Setup;

/// <summary>向导中的一个步骤，对应一个分类。</summary>
public sealed record SetupStep(
    string CategoryId,
    string TitleKey,
    string DescriptionKey,
    int Order,
    bool IsAdvanced);

/// <summary>向导步骤定义。步骤顺序即勾选顺序。</summary>
public static class SetupSteps
{
    /// <summary>全部步骤，按 Order 排序。</summary>
    public static readonly IReadOnlyList<SetupStep> All =
    [
        new("Appearance", "Step.Appearance.Title", "Step.Appearance.Desc", 10, false),
        new("Performance", "Step.Performance.Title", "Step.Performance.Desc", 20, false),
        new("Privacy", "Step.Privacy.Title", "Step.Privacy.Desc", 30, false),
        new("Storage", "Step.Storage.Title", "Step.Storage.Desc", 40, false),
        new("DeepSystem", "Step.DeepSystem.Title", "Step.DeepSystem.Desc", 90, true),
    ];

    /// <summary>按分类取步骤。</summary>
    public static SetupStep? Find(string categoryId)
        => All.FirstOrDefault(s => string.Equals(s.CategoryId, categoryId, StringComparison.Ordinal));

    /// <summary>
    /// 根据用户选择的感兴趣分类，解析出应展示的分类列表。
    /// <paramref name="includeUnselected"/> 为 true 时忽略选择，展示全部分类
    /// （对应设置页「启用未在兴趣标签页选择的内容」）。
    /// 顺序始终按步骤 Order 排列。
    /// </summary>
    public static IReadOnlyList<string> ResolveVisibleCategories(
        IEnumerable<string>? interestedCategories,
        bool includeUnselected)
    {
        // 兴趣筛选只涉及安全分类；深度系统步骤（IsAdvanced）不属于兴趣分类，
        // 无论是否「展示未选择的内容」都不应出现在这里（深度项由进阶开关单独控制）。
        var all = All
            .Where(s => !s.IsAdvanced)
            .OrderBy(s => s.Order)
            .Select(s => s.CategoryId)
            .ToList();
        if (includeUnselected)
        {
            return all;
        }

        var interested = new HashSet<string>(
            interestedCategories ?? [],
            StringComparer.Ordinal);

        return all.Where(interested.Contains).ToList();
    }
}
