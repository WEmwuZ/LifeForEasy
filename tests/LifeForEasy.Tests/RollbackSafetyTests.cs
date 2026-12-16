using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 回滚安全性测试。这组用例锁住最关键的不变量：
/// 回滚必须把值还原成"应用前的原始值"，绝不能写死默认值。
///
/// 修复前的实现里，若用户原本就是目标状态，应用后回滚会把它改坏。
/// 例如原本 HideFileExt=0（显示扩展名），回滚会写成 1（隐藏）。
/// </summary>
public sealed class RollbackSafetyTests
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
    public void 原本已是目标值时应用后回滚应保持原值()
    {
        var (engine, store) = Create();

        // 用户原本就显示扩展名（HideFileExt = 0）。
        store.SetInt(AdvancedPath, "HideFileExt", 0);

        var apply = engine.Apply(["Explorer.ShowFileExtensions"], "test");
        Assert.True(apply.AllSucceeded);

        var revert = engine.Revert(apply.SnapshotId);
        Assert.True(revert.AllSucceeded);

        // 回滚后仍然是 0，不能被改成 1。
        Assert.Equal(0, store.GetInt(AdvancedPath, "HideFileExt"));
    }

    [Fact]
    public void 原本为其他值时应精确还原该值()
    {
        var (engine, store) = Create();

        // 用户原本是"不显示扩展名"以外的某种状态，这里用 2 模拟非默认值。
        store.SetInt(AdvancedPath, "HideFileExt", 2);

        var apply = engine.Apply(["Explorer.ShowFileExtensions"], "test");
        Assert.True(apply.AllSucceeded);
        Assert.Equal(0, store.GetInt(AdvancedPath, "HideFileExt"));

        engine.Revert(apply.SnapshotId);

        // 必须回到原来的 2，而不是 1。
        Assert.Equal(2, store.GetInt(AdvancedPath, "HideFileExt"));
    }

    [Fact]
    public void 原本不存在的值回滚后应恢复为不存在()
    {
        var (engine, store) = Create();

        // 用户从未设置过这个值。
        Assert.Null(store.GetInt(AdvancedPath, "LaunchTo"));

        var apply = engine.Apply(["Explorer.OpenToThisPc"], "test");
        Assert.True(apply.AllSucceeded);
        Assert.Equal(1, store.GetInt(AdvancedPath, "LaunchTo"));

        engine.Revert(apply.SnapshotId);

        // 必须恢复成"不存在"，而不是写入某个默认值。
        Assert.Null(store.GetInt(AdvancedPath, "LaunchTo"));
    }

    [Fact]
    public void 多个配置项批量回滚应全部精确还原()
    {
        var (engine, store) = Create();

        store.SetInt(AdvancedPath, "HideFileExt", 0);
        store.SetInt(AdvancedPath, "Hidden", 2);

        var ids = new[]
        {
            "Explorer.ShowFileExtensions",
            "Explorer.ShowHiddenFiles",
            "Explorer.OpenToThisPc",
        };

        var apply = engine.Apply(ids, "batch");
        Assert.True(apply.AllSucceeded);

        var revert = engine.Revert(apply.SnapshotId);
        Assert.True(revert.AllSucceeded);

        Assert.Equal(0, store.GetInt(AdvancedPath, "HideFileExt"));
        Assert.Equal(2, store.GetInt(AdvancedPath, "Hidden"));
        Assert.Null(store.GetInt(AdvancedPath, "LaunchTo"));
    }

    [Fact]
    public void 空选择不应被判定为成功()
    {
        var (engine, _) = Create();

        var report = engine.Apply([], "empty");

        Assert.False(report.AllSucceeded);
        Assert.Empty(report.Results);
    }

    [Fact]
    public void 同一快照不应被重复回滚()
    {
        var (engine, store) = Create();

        store.SetInt(AdvancedPath, "HideFileExt", 2);

        var apply = engine.Apply(["Explorer.ShowFileExtensions"], "once");
        engine.Revert(apply.SnapshotId);

        var second = engine.Revert(apply.SnapshotId);

        Assert.False(second.AllSucceeded);
        Assert.Contains(second.Results, r => r.Message!.Contains("已全部回滚"));
        Assert.Equal(2, store.GetInt(AdvancedPath, "HideFileExt"));
    }

    [Fact]
    public void 不存在的快照应返回失败()
    {
        var (engine, _) = Create();

        var report = engine.Revert(Guid.NewGuid());

        Assert.False(report.AllSucceeded);
        Assert.Contains(report.Results, r => r.Message!.Contains("快照不存在"));
    }
}