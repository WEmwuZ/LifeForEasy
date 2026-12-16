using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 深度区提权分流测试。用假执行器验证引擎逻辑，不触发真实 UAC。
/// </summary>
public sealed class DeepElevationTests
{
    /// <summary>假提权执行器：把请求直接写进内存存储，模拟提权侧行为。</summary>
    private sealed class FakeExecutor(InMemoryUserValueStore store, bool available = true) : IElevatedExecutor
    {
        public List<ElevatedRequest> Requests { get; } = [];

        public bool IsAvailable { get; } = available;

        public ElevatedResponse Execute(ElevatedRequest request)
        {
            Requests.Add(request);

            var items = new List<ElevatedItemResult>();
            foreach (var change in request.Changes)
            {
                store.SetRaw(change.Hive, change.RelativePath, change.Name, change.Value);
                items.Add(new ElevatedItemResult(change.TweakId, true, null));
            }

            return ElevatedResponse.Ok(items);
        }
    }

    private static (TweakEngine Engine, InMemoryUserValueStore Store, FakeExecutor Executor) Create(
        bool elevationAvailable = true)
    {
        var store = new InMemoryUserValueStore();
        var context = new TweakContext(store);
        var catalog = BuiltInCatalog.Create();
        var executor = new FakeExecutor(store, elevationAvailable);
        var engine = new TweakEngine(catalog, context, new InMemorySnapshotStore(), executor);
        return (engine, store, executor);
    }

    [Fact]
    public void 深度项应走提权通道而不是直接写注册表()
    {
        var (engine, store, executor) = Create();

        var report = engine.Apply(["DeepSystem.LimitDiagnosticData"], "deep");

        Assert.True(report.AllSucceeded);
        Assert.Single(executor.Requests);
        Assert.Equal(
            1,
            store.GetRaw(
                RegistryHive.LocalMachine,
                @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
                "AllowTelemetry").AsInt());
    }

    [Fact]
    public void 多个深度项应合并成一次提权请求()
    {
        var (engine, _, executor) = Create();

        var ids = new[]
        {
            "DeepSystem.LimitDiagnosticData",
            "DeepSystem.DisableWebSearchInStart",
        };

        var report = engine.Apply(ids, "deep-batch");

        Assert.True(report.AllSucceeded);

        // 只弹一次 UAC，而不是三次。
        Assert.Single(executor.Requests);
        Assert.Equal(2, executor.Requests[0].Changes.Count);
    }

    [Fact]
    public void 用户级与深度项混合应用应只提权一次()
    {
        var (engine, store, executor) = Create();

        var ids = new[]
        {
            "Explorer.ShowFileExtensions",
            "DeepSystem.LimitDiagnosticData",
        };

        var report = engine.Apply(ids, "mixed");

        Assert.True(report.AllSucceeded);

        // 用户级项直接写，深度项走一次提权。
        Assert.Null(store.GetRaw(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt").AsInt() == 1 ? "bad" : null);
        Assert.Equal(0, store.GetInt(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));
        Assert.Single(executor.Requests);
        Assert.Single(executor.Requests[0].Changes);
        Assert.Equal("DeepSystem.LimitDiagnosticData", executor.Requests[0].Changes[0].TweakId);
    }

    [Fact]
    public void 提权不可用时深度项应报告失败而不是静默成功()
    {
        var (engine, _, _) = Create(elevationAvailable: false);

        var report = engine.Apply(["DeepSystem.LimitDiagnosticData"], "no-elevation");

        Assert.False(report.AllSucceeded);
        Assert.Contains(report.Results, r => r.Message!.Contains("提权通道不可用"));
    }

    [Fact]
    public void 深度项回滚应携带原始值走提权()
    {
        var (engine, store, executor) = Create();

        // 先让机器级值处于某个非目标状态。
        store.SetRaw(
            RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "AllowTelemetry",
            RawValue.Dword(3));

        var apply = engine.Apply(["DeepSystem.LimitDiagnosticData"], "deep");
        Assert.True(apply.AllSucceeded);

        executor.Requests.Clear();
        var revert = engine.Revert(apply.SnapshotId);

        Assert.True(revert.AllSucceeded);
        Assert.Single(executor.Requests);

        // 回滚请求里携带的必须是原始值 3，而不是目标值 1。
        var change = executor.Requests[0].Changes[0];
        Assert.Equal(3, change.Value.Number);
        Assert.Equal(
            3,
            store.GetRaw(
                RegistryHive.LocalMachine,
                @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
                "AllowTelemetry").AsInt());
    }

    [Fact]
    public void 深度项原本不存在时回滚应恢复为不存在()
    {
        var (engine, store, executor) = Create();

        var apply = engine.Apply(["DeepSystem.DisableWebSearchInStart"], "deep");
        Assert.True(apply.AllSucceeded);

        engine.Revert(apply.SnapshotId);

        // 原本不存在，回滚后仍应不存在。
        Assert.Equal(
            RawValueKind.Missing,
            store.GetRaw(
                RegistryHive.LocalMachine,
                @"SOFTWARE\Policies\Microsoft\Windows\Search",
                "ConnectedSearchUseWeb").Kind);
    }

    [Fact]
    public void 提权请求应全部指向HKLM()
    {
        var (engine, _, executor) = Create();

        engine.Apply(
            ["DeepSystem.LimitDiagnosticData", "DeepSystem.DisableWebSearchInStart"],
            "hive-check");

        Assert.All(
            executor.Requests[0].Changes,
            c => Assert.Equal(RegistryHive.LocalMachine, c.Hive));
    }

    [Fact]
    public void 提权请求的操作类型应为apply()
    {
        var (engine, _, executor) = Create();

        engine.Apply(["DeepSystem.LimitDiagnosticData"], "op-check");

        Assert.Equal(ElevatedRequest.ApplyOperation, executor.Requests[0].Operation);
    }

    [Fact]
    public void 深度项默认不进入向导勾选()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplied("关", "开"));

        var plan = Core.Setup.SetupPlanBuilder.Build(catalog, states);

        var deepIds = catalog.All
            .Where(t => t.Risk == RiskLevel.Deep)
            .Select(t => t.Id)
            .ToList();

        Assert.NotEmpty(deepIds);
        Assert.All(deepIds, id => Assert.False(plan.IsSelected(id)));
    }
}
