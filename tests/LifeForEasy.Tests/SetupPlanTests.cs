using LifeForEasy.Core.Setup;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>向导计划的构建、勾选与深度项约束测试。</summary>
public sealed class SetupPlanTests
{
    private static SetupPlan CreatePlan(IReadOnlyDictionary<string, TweakState>? states = null)
    {
        var catalog = BuiltInCatalog.Create();
        states ??= catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplied("隐藏", "显示"));

        return SetupPlanBuilder.Build(catalog, states);
    }

    [Fact]
    public void 安全区未应用项应默认勾选()
    {
        var plan = CreatePlan();
        Assert.True(plan.SelectedCount > 0);
    }

    [Fact]
    public void 已应用项不应默认勾选()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.Applied("显示", "显示"));

        var plan = SetupPlanBuilder.Build(catalog, states);
        Assert.Equal(0, plan.SelectedCount);
    }

    [Fact]
    public void 不适用项不应进入计划()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplicable("不支持"));

        var plan = SetupPlanBuilder.Build(catalog, states);
        Assert.Empty(plan.Groups);
    }

    [Fact]
    public void 深度项永不默认勾选()
    {
        var catalog = new TweakCatalog().Register(new TweakDefinition
        {
            Id = "Deep.Test",
            DisplayNameKey = "x",
            CategoryId = TweakCategories.DeepSystem,
            Risk = RiskLevel.Deep,
            Scope = TweakScope.AllUsers,
            Detect = _ => TweakState.NotApplied("关", "开"),
            Apply = _ => TweakResult.Ok(),
            Revert = (_, _) => TweakResult.Ok(),
        });

        var plan = SetupPlanBuilder.Build(catalog, new Dictionary<string, TweakState>
        {
            ["Deep.Test"] = TweakState.NotApplied("关", "开"),
        });

        Assert.False(plan.IsSelected("Deep.Test"));
        Assert.Equal(0, plan.SelectedCount);
    }

    [Fact]
    public void 进阶关闭时深度步骤不应进入计划()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplied("关", "开"));

        var plan = SetupPlanBuilder.Build(catalog, states, includeAdvanced: false);

        // 深度分类整体不存在：界面上看不到，也勾不到。
        Assert.DoesNotContain(plan.Groups, g => g.Step.IsAdvanced);
        Assert.DoesNotContain(
            plan.AllOptions,
            o => o.Definition.Risk == RiskLevel.Deep);

        // 安全项仍然全部保留。
        Assert.NotEmpty(plan.Groups);
        Assert.NotEmpty(plan.SelectedIds);
    }

    [Fact]
    public void 进阶开启时深度步骤应进入计划且默认不勾()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplied("关", "开"));

        var plan = SetupPlanBuilder.Build(catalog, states, includeAdvanced: true);

        Assert.Contains(plan.Groups, g => g.Step.IsAdvanced);

        var deepIds = plan.AllOptions
            .Where(o => o.Definition.Risk == RiskLevel.Deep)
            .Select(o => o.Definition.Id)
            .ToList();

        Assert.NotEmpty(deepIds);
        Assert.All(deepIds, id => Assert.False(plan.IsSelected(id)));
    }

    [Fact]
    public void 深度步骤禁止一键全选()
    {
        var catalog = new TweakCatalog().Register(new TweakDefinition
        {
            Id = "Deep.A",
            DisplayNameKey = "x",
            CategoryId = TweakCategories.DeepSystem,
            Risk = RiskLevel.Deep,
            Scope = TweakScope.AllUsers,
            Detect = _ => TweakState.NotApplied(),
            Apply = _ => TweakResult.Ok(),
            Revert = (_, _) => TweakResult.Ok(),
        });

        var plan = SetupPlanBuilder.Build(catalog, new Dictionary<string, TweakState>
        {
            ["Deep.A"] = TweakState.NotApplied(),
        });

        plan.SetStepSelected(TweakCategories.DeepSystem, true);

        // 深度区分组不允许批量勾选，勾选状态应保持不变。
        Assert.False(plan.IsSelected("Deep.A"));
    }

    [Fact]
    public void 勾选与取消应正确反映到SelectedIds()
    {
        var plan = CreatePlan();
        var firstId = plan.AllOptions[0].Definition.Id;

        plan.SetSelected(firstId, true);
        Assert.Contains(firstId, plan.SelectedIds);

        plan.SetSelected(firstId, false);
        Assert.DoesNotContain(firstId, plan.SelectedIds);
    }

    [Fact]
    public void 未知配置项应抛异常()
    {
        var plan = CreatePlan();
        Assert.Throws<KeyNotFoundException>(() => plan.SetSelected("Not.Exist", true));
    }
}
