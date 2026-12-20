using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Setup;
using LifeForEasy.Core.Snapshots;
using LifeForEasy.Core.Tweaks;
using LifeForEasy.Core.Tweaks.BuiltIn;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// A0.020-fix 更新语义：完整右键菜单磁贴是声明式系统设置项，
/// 向当前用户注册表写入两条 CLSID InprocServer32 (默认) 值（空字符串），
/// 全局生效并支持按快照精确还原。全部使用内存存储与假提权执行器，
/// 不触碰真实注册表、不弹 UAC。
/// </summary>
public sealed class SystemMenuTweakTests
{
    /// <summary>假提权执行器：记录请求，可选返回成功（按配置项 Id 去重给出成功结果）。</summary>
    private sealed class RecordingElevator(bool available = true, bool succeed = false) : IElevatedExecutor
    {
        public List<ElevatedRequest> Requests { get; } = [];

        public bool IsAvailable { get; } = available;

        public ElevatedResponse Execute(ElevatedRequest request)
        {
            Requests.Add(request);
            if (!succeed)
            {
                return ElevatedResponse.Fail("模拟提权失败");
            }

            var items = request.Changes
                .Select(c => c.TweakId)
                .Distinct(StringComparer.Ordinal)
                .Select(id => new ElevatedItemResult(id, true, null))
                .ToList();
            return ElevatedResponse.Ok(items);
        }
    }

    private static TweakEngine EngineWith(
        InMemoryUserValueStore store,
        InMemorySnapshotStore snapshots,
        IElevatedExecutor? elevator = null)
        => new(
            BuiltInCatalog.Create(),
            new TweakContext(store),
            snapshots,
            elevator);

    private static void AssertBothWritten(InMemoryUserValueStore store)
    {
        Assert.Equal(
            RawValue.FromString(string.Empty),
            store.GetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName));
        Assert.Equal(
            RawValue.FromString(string.Empty),
            store.GetRaw(RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, SystemMenuTweak.DefaultValueName));
    }

    [Fact]
    public void 内置目录应包含完整右键菜单磁贴且为声明式双值绑定()
    {
        var catalog = BuiltInCatalog.Create();
        var tweak = catalog.Find(SystemMenuTweak.Id);

        Assert.NotNull(tweak);
        Assert.Equal("System.ShortcutMenu", SystemMenuTweak.Id);
        Assert.Equal("Tweak.SystemMenu.Name", SystemMenuTweak.DisplayNameResourceKey);
        Assert.Equal("Tweak.SystemMenu.Summary", SystemMenuTweak.SummaryResourceKey);
        Assert.Equal(TweakCategories.Appearance, tweak!.CategoryId);
        Assert.Equal(RiskLevel.Safe, tweak.Risk);
        Assert.Equal(TweakScope.CurrentUser, tweak.Scope);
        Assert.Equal(SystemMenuTweak.DisplayNameResourceKey, tweak.DisplayNameKey);
        Assert.Equal(SystemMenuTweak.SummaryResourceKey, tweak.SummaryKey);
        Assert.NotNull(tweak.Binding);
        Assert.Single(tweak.AdditionalBindings);
        Assert.Equal(2, tweak.AllBindings.Count);
        Assert.True(tweak.IsActionable);
        Assert.True(tweak.IsDeclarative);
        Assert.False(tweak.RequiresElevation);
        Assert.Null(tweak.Apply);
        Assert.Null(tweak.Detect);
        Assert.Null(tweak.Revert);

        // 系统快捷菜单磁贴应归入外观分类（现有分类标签不需要新增）。
        Assert.Contains(tweak, catalog.ByCategory(TweakCategories.Appearance));

        // 重复注册同一个 Id 必须被目录拒绝（Id 是稳定契约）。
        Assert.Throws<InvalidOperationException>(() => new TweakCatalog()
            .Register(SystemMenuTweak.Create())
            .Register(SystemMenuTweak.Create()));
    }

    [Fact]
    public void 两条绑定应分别指向用户给定的两个CLSID默认值()
    {
        var tweak = SystemMenuTweak.Create();
        var all = tweak.AllBindings;

        Assert.Equal(
            @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32",
            all[0].RelativePath);
        Assert.Equal(
            @"Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}\InprocServer32",
            all[1].RelativePath);

        foreach (var binding in all)
        {
            Assert.Equal(RegistryHive.CurrentUser, binding.Hive);
            Assert.Equal(string.Empty, binding.Name);
            Assert.Equal(RawValueKind.String, binding.Target.Kind);
            Assert.Equal(string.Empty, binding.Target.Text);
        }
    }

    [Fact]
    public void 初始未写入时检测应报告未启用()
    {
        var store = new InMemoryUserValueStore();
        var engine = EngineWith(store, new InMemorySnapshotStore());

        var state = engine.DetectOne(BuiltInCatalog.Create().Find(SystemMenuTweak.Id)!);

        Assert.Equal(TweakStateKind.NotApplied, state.Kind);
        Assert.Equal("未启用", state.CurrentValueText);
        Assert.Equal("启用", state.TargetValueText);
        Assert.True(state.IsSelectable);
    }

    [Fact]
    public void 两条值都写入才算已应用且只写一条报告部分写入()
    {
        var store = new InMemoryUserValueStore();
        var engine = EngineWith(store, new InMemorySnapshotStore());
        var tweak = BuiltInCatalog.Create().Find(SystemMenuTweak.Id)!;

        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName,
            RawValue.FromString(string.Empty));
        var partial = engine.DetectOne(tweak);
        Assert.Equal(TweakStateKind.NotApplied, partial.Kind);
        Assert.Equal("部分写入（1/2）", partial.CurrentValueText);

        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, SystemMenuTweak.DefaultValueName,
            RawValue.FromString(string.Empty));
        var applied = engine.DetectOne(tweak);
        Assert.Equal(TweakStateKind.Applied, applied.Kind);
        Assert.Equal("已启用", applied.CurrentValueText);

        // 只有第二项存在也算部分写入。
        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName,
            RawValue.Missing);
        var onlySecond = engine.DetectOne(tweak);
        Assert.Equal(TweakStateKind.NotApplied, onlySecond.Kind);
        Assert.Equal("部分写入（1/2）", onlySecond.CurrentValueText);
    }

    [Fact]
    public void 非空字符串不等于空字符串目标值()
    {
        var store = new InMemoryUserValueStore();
        var engine = EngineWith(store, new InMemorySnapshotStore());
        var tweak = BuiltInCatalog.Create().Find(SystemMenuTweak.Id)!;

        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName,
            RawValue.FromString("C:\\legacy.dll"));
        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, SystemMenuTweak.DefaultValueName,
            RawValue.FromString(string.Empty));

        var state = engine.DetectOne(tweak);
        Assert.Equal(TweakStateKind.NotApplied, state.Kind);
        Assert.Equal("部分写入（1/2）", state.CurrentValueText);
    }

    [Fact]
    public void Apply应同时写入两条值并保存两个原始值快照()
    {
        var store = new InMemoryUserValueStore();
        var snapshots = new InMemorySnapshotStore();
        var engine = EngineWith(store, snapshots);

        var report = engine.Apply([SystemMenuTweak.Id], "optimize-tile");

        Assert.True(report.AllSucceeded);
        Assert.True(report.HasWork);
        var result = Assert.Single(report.Results);
        Assert.Equal(SystemMenuTweak.Id, result.TweakId);
        AssertBothWritten(store);

        var snapshot = Assert.Single(snapshots.All());
        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(SystemMenuTweak.Id, entry.TweakId);
        Assert.Equal(RawValue.Missing, entry.PriorValue);
        Assert.Single(entry.AdditionalPriorValues);
        Assert.Equal(RawValue.Missing, entry.AdditionalPriorValues[0]);

        var state = engine.DetectOne(BuiltInCatalog.Create().Find(SystemMenuTweak.Id)!);
        Assert.Equal(TweakStateKind.Applied, state.Kind);
    }

    [Fact]
    public void 回滚应删除原本不存在的两个值并标记快照已还原()
    {
        var store = new InMemoryUserValueStore();
        var snapshots = new InMemorySnapshotStore();
        var engine = EngineWith(store, snapshots);

        var apply = engine.Apply([SystemMenuTweak.Id], "optimize-tile");
        Assert.True(apply.AllSucceeded);
        var revert = engine.RevertLatest(SystemMenuTweak.Id);

        Assert.True(revert.AllSucceeded);
        Assert.Empty(store.Dump());
        Assert.True(snapshots.Get(apply.SnapshotId)!.IsFullyReverted);

        // 没有可还原记录时再还原应如实失败。
        var again = engine.RevertLatest(SystemMenuTweak.Id);
        Assert.False(again.AllSucceeded);
        Assert.Contains(again.Results, r => r.Message!.Contains("没有可还原的执行记录"));
    }

    [Fact]
    public void 回滚应按快照精确还原两个原有值及类型()
    {
        var store = new InMemoryUserValueStore();
        var snapshots = new InMemorySnapshotStore();
        var engine = EngineWith(store, snapshots);

        var oldPrimary = RawValue.FromString("C:\\Legacy\\old.dll");
        var oldSecondary = RawValue.Dword(7);
        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName, oldPrimary);
        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, SystemMenuTweak.DefaultValueName, oldSecondary);

        var apply = engine.Apply([SystemMenuTweak.Id], "optimize-tile");
        Assert.True(apply.AllSucceeded);
        AssertBothWritten(store);

        var entry = Assert.Single(snapshots.Get(apply.SnapshotId)!.Entries);
        Assert.Equal(oldPrimary, entry.PriorValue);
        Assert.Single(entry.AdditionalPriorValues);
        Assert.Equal(oldSecondary, entry.AdditionalPriorValues[0]);

        var revert = engine.RevertLatest(SystemMenuTweak.Id);
        Assert.True(revert.AllSucceeded);

        Assert.Equal(oldPrimary, store.GetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName));
        Assert.Equal(oldSecondary, store.GetRaw(RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, SystemMenuTweak.DefaultValueName));
        Assert.True(snapshots.Get(apply.SnapshotId)!.IsFullyReverted);
    }

    [Fact]
    public void ApplyWithElevation应把两条注册表值连同原始值交给提权通道()
    {
        var store = new InMemoryUserValueStore();
        var snapshots = new InMemorySnapshotStore();
        var elevator = new RecordingElevator(succeed: false);
        var engine = EngineWith(store, snapshots, elevator);

        var oldSecondary = RawValue.FromString("old");
        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, SystemMenuTweak.DefaultValueName, oldSecondary);

        var report = engine.ApplyWithElevation([SystemMenuTweak.Id], "optimize-tile");

        Assert.False(report.AllSucceeded);
        var request = Assert.Single(elevator.Requests);
        Assert.Equal(ElevatedRequest.ApplyOperation, request.Operation);
        Assert.Equal(2, request.Changes.Count);
        Assert.All(request.Changes, c => Assert.Equal(SystemMenuTweak.Id, c.TweakId));

        Assert.Equal(SystemMenuTweak.PrimaryPath, request.Changes[0].RelativePath);
        Assert.Equal(SystemMenuTweak.DefaultValueName, request.Changes[0].Name);
        Assert.Equal(string.Empty, request.Changes[0].Value.Text);
        Assert.Equal(RawValueKind.String, request.Changes[0].Value.Kind);
        Assert.Equal(RegistryHive.CurrentUser, request.Changes[0].Hive);
        Assert.NotNull(request.Changes[0].PriorValue);
        Assert.Equal(RawValue.Missing, request.Changes[0].PriorValue);

        Assert.Equal(SystemMenuTweak.SecondaryPath, request.Changes[1].RelativePath);
        Assert.Equal(string.Empty, request.Changes[1].Value.Text);
        Assert.NotNull(request.Changes[1].PriorValue);
        Assert.Equal(oldSecondary, request.Changes[1].PriorValue);

        // 假提权执行器不写内存存储，主进程也不应绕过提权直接写：
        // 原有的第二个值保持不动，原本不存在的第一个值仍不存在。
        Assert.Equal(
            RawValue.Missing,
            store.GetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName));
        Assert.Equal(
            oldSecondary,
            store.GetRaw(RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, SystemMenuTweak.DefaultValueName));
    }

    [Fact]
    public void 提权通道不可用时声明式完整右键菜单项不应回退用户态()
    {
        var store = new InMemoryUserValueStore();
        var elevator = new RecordingElevator(available: false);
        var engine = EngineWith(store, new InMemorySnapshotStore(), elevator);

        var report = engine.ApplyWithElevation([SystemMenuTweak.Id], "optimize-tile");

        Assert.False(report.AllSucceeded);
        Assert.Contains(report.Results, r => r.Message!.Contains("提权通道不可用"));
        Assert.Empty(elevator.Requests);
        Assert.Empty(store.Dump());
    }

    [Fact]
    public void 提权入口成功时记录两项原始值并可经提权入口逐项还原()
    {
        var store = new InMemoryUserValueStore();
        var snapshots = new InMemorySnapshotStore();
        var elevator = new RecordingElevator(succeed: true);
        var engine = EngineWith(store, snapshots, elevator);

        var oldPrimary = RawValue.FromString("old-primary");
        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName, oldPrimary);

        var apply = engine.ApplyWithElevation([SystemMenuTweak.Id], "optimize-tile");
        Assert.True(apply.AllSucceeded);
        var snapshot = Assert.Single(snapshots.All());
        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(oldPrimary, entry.PriorValue);
        Assert.Single(entry.AdditionalPriorValues);
        Assert.Equal(RawValue.Missing, entry.AdditionalPriorValues[0]);

        var revert = engine.RevertLatestWithElevation(SystemMenuTweak.Id);
        Assert.True(revert.AllSucceeded);
        Assert.Equal(2, elevator.Requests.Count);
        var revertRequest = elevator.Requests[1];
        Assert.Equal(ElevatedRequest.RevertOperation, revertRequest.Operation);
        Assert.Equal(2, revertRequest.Changes.Count);

        // 回滚请求的 Value 是要写回的原值，逐条对应两个绑定。
        Assert.Equal(oldPrimary, revertRequest.Changes[0].Value);
        Assert.Equal(SystemMenuTweak.PrimaryPath, revertRequest.Changes[0].RelativePath);
        Assert.Equal(RawValue.Missing, revertRequest.Changes[1].Value);
        Assert.Equal(SystemMenuTweak.SecondaryPath, revertRequest.Changes[1].RelativePath);

        Assert.True(snapshots.Get(snapshot.Id)!.IsFullyReverted);
        var again = engine.RevertLatestWithElevation(SystemMenuTweak.Id);
        Assert.False(again.AllSucceeded);
        Assert.Contains(again.Results, r => r.Message!.Contains("没有可还原的执行记录"));
    }

    [Fact]
    public void 快照缺少附加原值时回滚应拒绝且不改动注册表()
    {
        var store = new InMemoryUserValueStore();
        var snapshots = new InMemorySnapshotStore();
        var original = RawValue.FromString("keep-me");
        store.SetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName, original);

        snapshots.Save(new Snapshot(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "legacy",
            [new SnapshotEntry(SystemMenuTweak.Id, RawValue.Missing, DateTimeOffset.UtcNow)]));

        var engine = EngineWith(store, snapshots);
        var revert = engine.RevertLatest(SystemMenuTweak.Id);

        Assert.False(revert.AllSucceeded);
        Assert.Contains(revert.Results, r => r.Message!.Contains("快照缺少附加原值"));
        Assert.Equal(original, store.GetRaw(RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, SystemMenuTweak.DefaultValueName));
    }

    [Fact]
    public void 默认项提权白名单应登记两条路径并拒绝伪造路径()
    {
        Assert.True(DefaultTweakWhitelist.Contains(SystemMenuTweak.Id));
        var entries = DefaultTweakWhitelist.FindAll(SystemMenuTweak.Id);
        Assert.Equal(2, entries.Count);
        Assert.Equal(SystemMenuTweak.PrimaryPath, entries[0].RelativePath);
        Assert.Equal(SystemMenuTweak.SecondaryPath, entries[1].RelativePath);

        Assert.True(DefaultTweakWhitelist.Matches(
            SystemMenuTweak.Id, RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, string.Empty));
        Assert.True(DefaultTweakWhitelist.Matches(
            SystemMenuTweak.Id, RegistryHive.CurrentUser, SystemMenuTweak.SecondaryPath, string.Empty));

        // 合法 Id 搭配伪造路径、伪造值名、伪造根键都必须拒绝。
        Assert.False(DefaultTweakWhitelist.Matches(
            SystemMenuTweak.Id, RegistryHive.CurrentUser, @"Software\Classes\CLSID\{11111111-1111-1111-1111-111111111111}\InprocServer32", string.Empty));
        Assert.False(DefaultTweakWhitelist.Matches(
            SystemMenuTweak.Id, RegistryHive.CurrentUser, SystemMenuTweak.PrimaryPath, "NotDefault"));
        Assert.False(DefaultTweakWhitelist.Matches(
            SystemMenuTweak.Id, RegistryHive.LocalMachine, SystemMenuTweak.PrimaryPath, string.Empty));

        // 完整右键菜单项是安全默认项，不属于需要管理员权限的深度项白名单。
        Assert.False(ElevatedWhitelist.Contains(SystemMenuTweak.Id));
    }

    [Fact]
    public void 系统菜单磁贴右键菜单应与普通磁贴一致不再包含一次性触发项()
    {
        var actions = TileContextMenu.Build(canRevert: false, isFavorite: false);

        Assert.Equal(5, actions.Count);
        Assert.Equal(
            [
                TileContextActionKind.Execute,
                TileContextActionKind.Revert,
                TileContextActionKind.Separator,
                TileContextActionKind.Favorite,
                TileContextActionKind.Hide,
            ],
            actions.Select(a => a.Kind));
        Assert.Equal("立即执行", actions[0].Text);
        Assert.True(actions[0].IsEnabled);
        Assert.Equal("还原", actions[1].Text);
        Assert.False(actions[1].IsEnabled);
        Assert.DoesNotContain(actions, a => a.Text.Contains("打开完整右键菜单"));
    }

    [Fact]
    public void 文案资源与内置兜底应登记完整右键菜单的名称和说明()
    {
        var root = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var textsPath = Path.Combine(
            root, "src", "LifeForEasy.App.WinUI", "Services", "TweakTexts.cs");
        var reswDir = Path.Combine(root, "src", "LifeForEasy.App.WinUI", "Strings");
        var zhResw = Path.Combine(reswDir, "zh-CN", "Resources.resw");
        var defaultResw = Path.Combine(reswDir, "Resources.resw");

        if (!File.Exists(textsPath) || !File.Exists(zhResw) || !File.Exists(defaultResw))
        {
            return; // 源码树不在测试运行目录附近时跳过（与既有回归测试一致）。
        }

        var texts = File.ReadAllText(textsPath);
        Assert.Contains($"[\"{SystemMenuTweak.Id}\"]", texts);
        Assert.Contains("注册表", texts);

        foreach (var path in new[] { zhResw, defaultResw })
        {
            var document = System.Xml.Linq.XDocument.Load(path);
            var values = document.Root!
                .Elements("data")
                .ToDictionary(
                    e => (string?)e.Attribute("name") ?? string.Empty,
                    e => e.Element("value")?.Value ?? string.Empty,
                    StringComparer.Ordinal);

            Assert.True(values.TryGetValue(SystemMenuTweak.DisplayNameResourceKey, out var name), path);
            Assert.False(string.IsNullOrWhiteSpace(name), path);
            Assert.True(values.TryGetValue(SystemMenuTweak.SummaryResourceKey, out var summary), path);
            Assert.False(string.IsNullOrWhiteSpace(summary), path);
            Assert.Contains("注册表", summary);
            Assert.Contains("还原", summary);
        }
    }

    [Fact]
    public void 规划向导时系统菜单磁贴应作为可选安全项且不归入深度步骤()
    {
        var catalog = BuiltInCatalog.Create();
        var states = catalog.All.ToDictionary(
            t => t.Id,
            _ => TweakState.NotApplied("关", "开"));
        states[SystemMenuTweak.Id] = TweakState.NotApplied("未启用", "启用");

        var plan = SetupPlanBuilder.Build(catalog, states, includeAdvanced: false);

        var option = plan.AllOptions.Single(o => o.Definition.Id == SystemMenuTweak.Id);
        Assert.False(option.Definition.Risk == RiskLevel.Deep);
        Assert.Equal(TweakStateKind.NotApplied, option.State.Kind);
        Assert.Contains(plan.Groups, g => g.Step.CategoryId == TweakCategories.Appearance);
        Assert.DoesNotContain(plan.Groups, g => g.Step.IsAdvanced);
    }

    [Fact]
    public void 提权变更JSON往返应保留空字符串原值与不存在的原值()
    {
        var withExistingOldValue = new ElevatedChange(
            SystemMenuTweak.Id,
            SystemMenuTweak.PrimaryPath,
            SystemMenuTweak.DefaultValueName,
            RegistryHive.CurrentUser,
            RawValue.FromString(string.Empty),
            RawValue.FromString("old"));
        var parsedExisting = ElevatedChange.FromJson(
            System.Text.Json.JsonDocument.Parse(withExistingOldValue.ToJson()).RootElement);
        Assert.NotNull(parsedExisting);
        Assert.Equal(RawValue.FromString("old"), parsedExisting!.PriorValue);
        Assert.Equal(RawValue.FromString(string.Empty), parsedExisting.Value);

        var withMissingOldValue = withExistingOldValue with { PriorValue = RawValue.Missing };
        var parsedMissing = ElevatedChange.FromJson(
            System.Text.Json.JsonDocument.Parse(withMissingOldValue.ToJson()).RootElement);
        Assert.NotNull(parsedMissing);
        // “应用前不存在”必须保持为 Missing，而不能退化成 null（回滚/失败恢复需据此删除值）。
        Assert.Equal(RawValue.Missing, parsedMissing!.PriorValue);

        // 回滚请求不携带先验值：PriorValue 保持 null。
        var revertChange = withExistingOldValue with { PriorValue = null };
        var parsedRevert = ElevatedChange.FromJson(
            System.Text.Json.JsonDocument.Parse(revertChange.ToJson()).RootElement);
        Assert.NotNull(parsedRevert);
        Assert.Null(parsedRevert!.PriorValue);
    }

    [Fact]
    public void 快照数据库应保存多值原始值并兼容旧库结构()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lfe-system-menu-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var dbPath = Path.Combine(dir, "snapshots.db");
        try
        {
            // 模拟旧版数据库：没有 AdditionalPriorJson 列。
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE Snapshot (
                        Id TEXT PRIMARY KEY,
                        CreatedAt TEXT NOT NULL,
                        Reason TEXT NOT NULL
                    );
                    CREATE TABLE SnapshotEntry (
                        SnapshotId TEXT NOT NULL,
                        TweakId TEXT NOT NULL,
                        PriorJson TEXT NOT NULL,
                        AppliedAt TEXT NOT NULL,
                        IsReverted INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (SnapshotId, TweakId)
                    );
                    """;
                command.ExecuteNonQuery();
            }

            using var store = new SqliteSnapshotStore(dbPath);
            var snapshot = new Snapshot(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                "system-menu-test",
                [new SnapshotEntry(SystemMenuTweak.Id, RawValue.FromString("old"), DateTimeOffset.UtcNow)
                {
                    AdditionalPriorValues = [RawValue.Dword(3)],
                }]);

            store.Save(snapshot);
            var loaded = store.Get(snapshot.Id)!;
            var entry = Assert.Single(loaded.Entries);
            Assert.Equal(RawValue.FromString("old"), entry.PriorValue);
            Assert.Single(entry.AdditionalPriorValues);
            Assert.Equal(RawValue.Dword(3), entry.AdditionalPriorValues[0]);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
