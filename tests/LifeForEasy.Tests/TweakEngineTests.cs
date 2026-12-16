using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 纵向切片测试：验证配置项的"检测 → 应用 → 回滚"完整链路。
/// 全部使用内存实现，不触碰真实注册表。
/// </summary>
public sealed class TweakEngineTests
{
    private const string AdvancedPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private static (TweakEngine Engine, InMemoryUserValueStore Store) CreateEngine()
    {
        var store = new InMemoryUserValueStore();
        var context = new TweakContext(store);
        var catalog = BuiltInCatalog.Create();
        var snapshots = new InMemorySnapshotStore();
        return (new TweakEngine(catalog, context, snapshots), store);
    }

    [Fact]
    public void 值不存在时检测应为未应用状态()
    {
        var (engine, _) = CreateEngine();
        var catalog = BuiltInCatalog.Create();
        var tweak = catalog.Find("Explorer.ShowFileExtensions")!;

        var state = engine.DetectOne(tweak);

        Assert.Equal(TweakStateKind.NotApplied, state.Kind);
        // 值不存在时展示"未设置"，而不是假装成某个已知状态。
        Assert.Equal("未设置", state.CurrentValueText);
        Assert.Equal("显示", state.TargetValueText);
    }

    [Fact]
    public void 应用后检测应为已应用状态且写入目标值()
    {
        var (engine, store) = CreateEngine();
        var catalog = BuiltInCatalog.Create();
        var tweak = catalog.Find("Explorer.ShowFileExtensions")!;

        var report = engine.Apply([tweak.Id], "test");

        Assert.True(report.AllSucceeded);
        Assert.Equal(0, store.GetInt(AdvancedPath, "HideFileExt"));

        var after = engine.DetectOne(tweak);
        Assert.Equal(TweakStateKind.Applied, after.Kind);
    }

    [Fact]
    public void 回滚后应还原为未应用状态()
    {
        var (engine, store) = CreateEngine();
        var catalog = BuiltInCatalog.Create();
        var ids = new[]
        {
            "Explorer.ShowFileExtensions",
            "Explorer.ShowHiddenFiles",
            "Explorer.OpenToThisPc",
        };

        var applyReport = engine.Apply(ids, "slice");
        Assert.True(applyReport.AllSucceeded);

        var revertReport = engine.Revert(applyReport.SnapshotId);
        Assert.True(revertReport.AllSucceeded);

        // 原本都不存在，回滚后应恢复成不存在。
        Assert.Null(store.GetInt(AdvancedPath, "HideFileExt"));
        Assert.Null(store.GetInt(AdvancedPath, "Hidden"));
        Assert.Null(store.GetInt(AdvancedPath, "LaunchTo"));
    }

    [Fact]
    public void 快照应记录全部成功应用的项()
    {
        var store = new InMemoryUserValueStore();
        var context = new TweakContext(store);
        var catalog = BuiltInCatalog.Create();
        var snapshots = new InMemorySnapshotStore();
        var engine = new TweakEngine(catalog, context, snapshots);

        var report = engine.Apply(["Explorer.ShowFileExtensions", "Explorer.OpenToThisPc"], "snapshot-test");

        Assert.True(report.AllSucceeded);
        var snapshot = snapshots.Get(report.SnapshotId);
        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot!.Entries.Count);
    }

    [Fact]
    public void 未知配置项应被预检拦截()
    {
        var (engine, _) = CreateEngine();

        var report = engine.Apply(["Not.Exist"], "bad");

        Assert.False(report.AllSucceeded);
        Assert.Contains(report.Results, r => r.Message!.Contains("未知的配置项"));
    }

    [Fact]
    public void 检测全部应覆盖目录中每一项()
    {
        var (engine, _) = CreateEngine();
        var catalog = BuiltInCatalog.Create();

        var states = engine.DetectAll();

        Assert.Equal(catalog.All.Count, states.Count);
    }
}