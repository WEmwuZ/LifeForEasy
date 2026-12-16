using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.Core.Setup;

/// <summary>
/// 根据配置项目录与检测结果，构建向导计划。
/// 默认勾选规则：安全区「未应用」项默认勾选；已应用项不勾；
/// 深度区一律不勾，必须用户逐项确认。
/// </summary>
public static class SetupPlanBuilder
{
    /// <summary>构建计划。</summary>
    /// <param name="catalog">配置项目录。</param>
    /// <param name="states">各配置项的检测状态。</param>
    /// <param name="includeAdvanced">
    /// 是否纳入深度进阶步骤。优化功能页默认不纳入，
    /// 只有用户在设置里打开进阶开关后才传 true。
    /// </param>
    /// <param name="includedCategories">
    /// 只纳入这些分类；null 表示不按分类过滤（保持全部分类）。
    /// 由用户在 OOBE「感兴趣的内容」里勾选的分类决定，空集合表示没有可展示分类。
    /// </param>
    public static SetupPlan Build(
        TweakCatalog catalog,
        IReadOnlyDictionary<string, TweakState> states,
        bool includeAdvanced = true,
        IReadOnlyCollection<string>? includedCategories = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(states);

        var categoryFilter = includedCategories is null
            ? null
            : new HashSet<string>(includedCategories, StringComparer.Ordinal);

        var groups = new List<SetupStepGroup>();

        foreach (var step in SetupSteps.All.OrderBy(s => s.Order))
        {
            // 兴趣标签只影响安全分类的取舍；深度系统项由进阶开关单独控制，
            // 不因兴趣标签未勾选而消失。
            if (categoryFilter is not null && !step.IsAdvanced && !categoryFilter.Contains(step.CategoryId))
            {
                continue;
            }

            // 进阶步骤在开关关闭时整体不进入计划，界面上看不到也勾不到。
            if (step.IsAdvanced && !includeAdvanced)
            {
                continue;
            }

            var options = new List<SetupOption>();

            foreach (var tweak in catalog.ByCategory(step.CategoryId))
            {
                // 不可执行的项（缺检测或应用委托）不进入向导。
                if (!tweak.IsActionable)
                {
                    continue;
                }

                var state = states.TryGetValue(tweak.Id, out var s)
                    ? s
                    : TweakState.Unknown();

                // 不适用的项不展示。
                if (state.Kind == TweakStateKind.NotApplicable)
                {
                    continue;
                }

                options.Add(new SetupOption(tweak, state, ShouldSelectByDefault(tweak, state)));
            }

            if (options.Count > 0)
            {
                groups.Add(new SetupStepGroup(step, options));
            }
        }

        return new SetupPlan(groups);
    }

    /// <summary>
    /// 默认勾选判定：深度区永不默认勾选；已应用项不勾（无需重复操作）；
    /// 其余未应用项默认勾选。
    /// </summary>
    private static bool ShouldSelectByDefault(TweakDefinition tweak, TweakState state)
    {
        if (tweak.Risk == RiskLevel.Deep)
        {
            return false;
        }

        return state.Kind == TweakStateKind.NotApplied;
    }
}
