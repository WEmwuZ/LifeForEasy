using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// "已应用项能否被重新执行"测试。
///
/// 场景：用户机器上某项已经处于目标值，检测结果为 Applied，
/// 因此默认不勾选。但用户可能想验证执行链路，或修复被外部改动的状态，
/// 此时应当允许手动勾选并重新应用。
/// </summary>
public sealed class ReapplyTests
{
    private const string AdvancedPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static (TweakEngine Engine, InMemoryUserValueStore Store) Create()
    {
        var store = new InMemoryUserValueStore();
        var context = new TweakContext(store);
        var catalog = BuiltInCatalog.Create();
        return (new TweakEngine(catalog, context, new InMemorySnapshotStore()), store);
    }

    [Fact]
    public void 已应用项应能被手动勾选并重新执行()
    {
        var (engine, store) = Create();

        // 先让它处于目标值（模拟用户机器现状）。
        store.SetInt(AdvancedPath, "HideFileExt", 0);

        var catalog = BuiltInCatalog.Create();
        var tweak = catalog.Find("Explorer.ShowFileExtensions")!;

        // 检测确实报告"已应用"。
        Assert.Equal(TweakStateKind.Applied, engine.DetectOne(tweak).Kind);

        // 但重新执行仍应成功（幂等）。
        var report = engine.Apply([tweak.Id], "reapply");

        Assert.True(report.AllSucceeded);
        Assert.Equal(0, store.GetInt(AdvancedPath, "HideFileExt"));
    }

    [Fact]
    public void 已应用项重新执行后快照应记录原值便于回滚()
    {
        var (engine, store) = Create();
        store.SetInt(AdvancedPath, "HideFileExt", 0);

        var report = engine.Apply(["Explorer.ShowFileExtensions"], "reapply");
        Assert.True(report.AllSucceeded);

        var revert = engine.Revert(report.SnapshotId);
        Assert.True(revert.AllSucceeded);

        // 回滚应回到 0（原值），而不是 1（旧实现的硬编码默认值）。
        Assert.Equal(0, store.GetInt(AdvancedPath, "HideFileExt"));
    }

    [Fact]
    public void 已应用项应仍出现在向导计划中()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.Applied("显示", "显示"));

        var plan = Core.Setup.SetupPlanBuilder.Build(catalog, states);

        // 已应用项不默认勾选，但必须仍然可见可勾。
        Assert.NotEmpty(plan.Groups);
        Assert.All(plan.AllOptions, o => Assert.True(o.State.IsSelectable));
        Assert.Equal(0, plan.SelectedCount);
    }

    [Fact]
    public void 已应用项勾选后应进入执行列表()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.Applied("显示", "显示"));

        var plan = Core.Setup.SetupPlanBuilder.Build(catalog, states);
        var firstId = plan.AllOptions[0].Definition.Id;

        plan.SetSelected(firstId, true);

        Assert.Contains(firstId, plan.SelectedIds);
    }
}