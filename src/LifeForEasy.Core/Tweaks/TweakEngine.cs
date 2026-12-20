using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Snapshots;

namespace LifeForEasy.Core.Tweaks;

/// <summary>单个配置项的执行结果。</summary>
public sealed record TweakExecutionResult(
    string TweakId,
    bool Success,
    string? Message);

/// <summary>一次批量应用或回滚的汇总结果。</summary>
public sealed record TweakRunReport(
    Guid SnapshotId,
    IReadOnlyList<TweakExecutionResult> Results,
    bool AllSucceeded)
{
    /// <summary>失败项数量。</summary>
    public int FailureCount => Results.Count(r => !r.Success);

    /// <summary>是否有实际执行的项。空报告不应被判定为成功。</summary>
    public bool HasWork => Results.Count > 0;
}

/// <summary>
/// 配置项执行引擎。流程固定为：预检 → 排序 → 分组（用户级 / 提权）→ 执行 → 记录原始值。
///
/// 关键不变量：
///   1. 回滚永远基于应用前记录的原始值，不做任何"猜测默认值"；
///   2. 用户级项与深度项分流：深度项走提权助手，不直接触碰 HKLM；
///   3. 提权会话合并：同一次操作里所有深度项打包成一个提权请求，只弹一次 UAC。
/// </summary>
public sealed class TweakEngine
{
    private readonly TweakCatalog _catalog;
    private readonly ITweakContext _context;
    private readonly ISnapshotStore _snapshotStore;
    private readonly IElevatedExecutor? _elevated;

    public TweakEngine(
        TweakCatalog catalog,
        ITweakContext context,
        ISnapshotStore snapshotStore,
        IElevatedExecutor? elevated = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(snapshotStore);
        _catalog = catalog;
        _context = context;
        _snapshotStore = snapshotStore;
        _elevated = elevated;
    }

    /// <summary>提权通道是否可用。</summary>
    public bool IsElevationAvailable => _elevated?.IsAvailable ?? false;

    /// <summary>检测全部配置项状态。</summary>
    public IReadOnlyDictionary<string, TweakState> DetectAll()
    {
        var result = new Dictionary<string, TweakState>(StringComparer.Ordinal);
        foreach (var tweak in _catalog.All)
        {
            result[tweak.Id] = DetectOne(tweak);
        }

        return result;
    }

    /// <summary>检测单个配置项。</summary>
    public TweakState DetectOne(TweakDefinition tweak)
    {
        ArgumentNullException.ThrowIfNull(tweak);

        try
        {
            if (tweak.Binding is { } binding)
            {
                var bindings = tweak.AllBindings;
                if (bindings.Count == 1)
                {
                    var current = binding.Read(_context.UserValues);
                    return binding.IsSatisfiedBy(current)
                        ? TweakState.Applied(current.ToDisplayText(), binding.TargetDisplayText)
                        : TweakState.NotApplied(current.ToDisplayText(), binding.TargetDisplayText);
                }

                // 多值绑定：全部值都命中目标才算已应用，否则报告已写入的数量。
                var satisfied = 0;
                foreach (var item in bindings)
                {
                    if (item.IsSatisfiedBy(item.Read(_context.UserValues)))
                    {
                        satisfied++;
                    }
                }

                if (satisfied == bindings.Count)
                {
                    return TweakState.Applied("已启用", binding.TargetDisplayText);
                }

                var currentText = satisfied > 0
                    ? $"部分写入（{satisfied}/{bindings.Count}）"
                    : "未启用";
                return TweakState.NotApplied(currentText, binding.TargetDisplayText);
            }

            return tweak.Detect is null
                ? TweakState.NotApplicable("该项不提供状态检测")
                : tweak.Detect(_context);
        }
        catch (Exception ex)
        {
            return TweakState.Unknown(ex.Message);
        }
    }

    /// <summary>读取配置项的原始值，供快照记录。</summary>
    public RawValue ReadPriorValue(TweakDefinition tweak)
    {
        ArgumentNullException.ThrowIfNull(tweak);

        if (tweak.Binding is not null)
        {
            return ReadPriorValues(tweak)[0];
        }

        return RawValue.Missing;
    }

    /// <summary>
    /// 读取配置项全部声明式绑定对应的原始值，顺序与 <see cref="TweakDefinition.AllBindings"/> 一致。
    /// 某个值读取失败（比如无权限读 HKLM）时该项记为 Missing，不阻塞其它值的读取。
    /// </summary>
    public IReadOnlyList<RawValue> ReadPriorValues(TweakDefinition tweak)
    {
        ArgumentNullException.ThrowIfNull(tweak);

        var bindings = tweak.AllBindings;
        if (bindings.Count == 0)
        {
            return [RawValue.Missing];
        }

        var values = new List<RawValue>(bindings.Count);
        foreach (var binding in bindings)
        {
            try
            {
                values.Add(binding.Read(_context.UserValues));
            }
            catch (InvalidOperationException)
            {
                // 读取失败时视为未知；后续按该值原样还原时保持既有 Missing 语义。
                values.Add(RawValue.Missing);
            }
        }

        return values;
    }

    /// <summary>
    /// 批量应用。失败项不中断后续项。
    /// 只有成功应用的项才写入快照，且快照记录的是应用前的原始值。
    /// </summary>
    public TweakRunReport Apply(IEnumerable<string> selectedIds, string reason)
    {
        ArgumentNullException.ThrowIfNull(selectedIds);
        var selected = selectedIds.ToList();

        if (selected.Count == 0)
        {
            return new TweakRunReport(Guid.Empty, [], false);
        }

        var preflight = _catalog.Preflight(selected);
        if (!preflight.IsValid)
        {
            var blocked = preflight.Errors
                .Select((message, index) => new TweakExecutionResult($"preflight-{index}", false, message))
                .ToList();
            return new TweakRunReport(Guid.Empty, blocked, false);
        }

        var ordered = _catalog.ResolveExecutionOrder(selected);
        var results = new List<TweakExecutionResult>();
        var entries = new List<SnapshotEntry>();

        // 应用前抓全部原始值（含附加绑定），顺序绝不能颠倒。
        var priors = ordered.ToDictionary(t => t.Id, t => ReadPriorValues(t), StringComparer.Ordinal);

        var (userLevel, elevated) = Partition(ordered);

        // 用户级项直接执行。
        foreach (var tweak in userLevel)
        {
            try
            {
                var outcome = ApplyOne(tweak, priors[tweak.Id]);
                results.Add(new TweakExecutionResult(tweak.Id, outcome.Success, outcome.Message));

                if (outcome.Success)
                {
                    entries.Add(CreateSnapshotEntry(tweak.Id, priors[tweak.Id]));
                }
            }
            catch (Exception ex)
            {
                results.Add(new TweakExecutionResult(tweak.Id, false, ex.Message));
            }
        }

        // 深度项合并成一次提权请求。
        if (elevated.Count > 0)
        {
            var elevatedResults = ApplyElevated(elevated, priors);
            results.AddRange(elevatedResults);

            foreach (var result in elevatedResults.Where(r => r.Success))
            {
                entries.Add(CreateSnapshotEntry(result.TweakId, priors[result.TweakId]));
            }
        }

        var snapshot = new Snapshot(Guid.NewGuid(), DateTimeOffset.UtcNow, reason, entries);
        _snapshotStore.Save(snapshot);

        var allOk = results.Count > 0 && results.All(r => r.Success);
        return new TweakRunReport(snapshot.Id, results, allOk);
    }

    /// <summary>
    /// 按快照回滚，把原始值原样写回。
    /// 已回滚过的快照拒绝再次回滚。
    /// </summary>
    public TweakRunReport Revert(Guid snapshotId)
    {
        var snapshot = _snapshotStore.Get(snapshotId);
        if (snapshot is null)
        {
            return new TweakRunReport(
                snapshotId,
                [new TweakExecutionResult("snapshot", false, "快照不存在")],
                false);
        }

        if (!snapshot.HasEntries)
        {
            return new TweakRunReport(
                snapshotId,
                [new TweakExecutionResult("snapshot", false, "该快照没有可回滚的项")],
                false);
        }

        if (snapshot.IsFullyReverted)
        {
            return new TweakRunReport(
                snapshotId,
                [new TweakExecutionResult("snapshot", false, "该快照已全部回滚")],
                false);
        }

        var pending = snapshot.RevertOrder
            .Where(e => !e.IsReverted)
            .Select(e => _catalog.Find(e.TweakId))
            .Where(t => t is not null)
            .Cast<TweakDefinition>()
            .ToList();

        var results = new List<TweakExecutionResult>();
        var working = snapshot;

        var (userLevel, elevatedTweaks) = Partition(
            pending.OrderBy(t => t.Id, StringComparer.Ordinal).ToList());

        // 用户级项按快照倒序回滚。
        foreach (var entry in snapshot.RevertOrder.Where(e => !e.IsReverted))
        {
            var tweak = userLevel.FirstOrDefault(t => t.Id == entry.TweakId);
            if (tweak is null)
            {
                continue;
            }

            try
            {
                var outcome = RevertOne(tweak, entry);
                results.Add(new TweakExecutionResult(tweak.Id, outcome.Success, outcome.Message));

                if (outcome.Success)
                {
                    working = working.MarkReverted(tweak.Id);
                }
            }
            catch (Exception ex)
            {
                results.Add(new TweakExecutionResult(tweak.Id, false, ex.Message));
            }
        }

        // 深度项合并成一次提权请求。
        if (elevatedTweaks.Count > 0)
        {
            var elevatedResults = RevertElevated(elevatedTweaks, snapshot);
            results.AddRange(elevatedResults);

            foreach (var result in elevatedResults.Where(r => r.Success))
            {
                working = working.MarkReverted(result.TweakId);
            }
        }

        // 目录里已不存在的项如实报告。
        var missing = snapshot.RevertOrder
            .Where(e => !e.IsReverted && _catalog.Find(e.TweakId) is null)
            .Select(e => new TweakExecutionResult(e.TweakId, false, "配置项已不存在"))
            .ToList();
        results.AddRange(missing);

        _snapshotStore.Save(working);

        var allOk = results.Count > 0 && results.All(r => r.Success);
        return new TweakRunReport(snapshotId, results, allOk);
    }

    /// <summary>
    /// 只回滚快照中的某一项。磁贴逐个执行后需要单独还原，
    /// 不能因为回滚一项而连带影响同一快照里的其它项。
    /// 成功后把该项标记为已回滚并保存快照。
    /// </summary>
    public TweakRunReport RevertTweak(Guid snapshotId, string tweakId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tweakId);

        var snapshot = _snapshotStore.Get(snapshotId);
        if (snapshot is null)
        {
            return new TweakRunReport(
                snapshotId,
                [new TweakExecutionResult(tweakId, false, "快照不存在")],
                false);
        }

        var entry = snapshot.Entries.FirstOrDefault(e =>
            string.Equals(e.TweakId, tweakId, StringComparison.Ordinal) && !e.IsReverted);
        if (entry is null)
        {
            return new TweakRunReport(
                snapshotId,
                [new TweakExecutionResult(tweakId, false, "该项没有可回滚的变更")],
                false);
        }

        var tweak = _catalog.Find(tweakId);
        if (tweak is null)
        {
            return new TweakRunReport(
                snapshotId,
                [new TweakExecutionResult(tweakId, false, "配置项已不存在")],
                false);
        }

        var results = new List<TweakExecutionResult>();
        var success = false;

        if (tweak.RequiresElevation && tweak.Binding is not null)
        {
            var elevatedResults = RevertElevated([tweak], snapshot);
            results.AddRange(elevatedResults);
            success = elevatedResults.Count > 0 && elevatedResults.All(r => r.Success);
        }
        else
        {
            try
            {
                var outcome = RevertOne(tweak, entry);
                results.Add(new TweakExecutionResult(tweakId, outcome.Success, outcome.Message));
                success = outcome.Success;
            }
            catch (Exception ex)
            {
                results.Add(new TweakExecutionResult(tweakId, false, ex.Message));
            }
        }

        if (success)
        {
            _snapshotStore.Save(snapshot.MarkReverted(tweakId));
        }

        var allOk = results.Count > 0 && results.All(r => r.Success);
        return new TweakRunReport(snapshotId, results, allOk);
    }

    /// <summary>
    /// 还原某个配置项最近一次尚未回滚的变更。
    /// 供磁贴逐项还原使用：不再提供全局「全部还原」按钮，
    /// 每个磁贴只回滚自己最近一次执行留下的快照条目。
    /// </summary>
    public TweakRunReport RevertLatest(string tweakId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tweakId);

        foreach (var snapshot in _snapshotStore.All())
        {
            if (snapshot.Entries.Any(e =>
                    string.Equals(e.TweakId, tweakId, StringComparison.Ordinal) && !e.IsReverted))
            {
                return RevertTweak(snapshot.Id, tweakId);
            }
        }

        return new TweakRunReport(
            Guid.Empty,
            [new TweakExecutionResult(tweakId, false, "没有可还原的执行记录")],
            false);
    }

    /// <summary>
    /// 优化功能页的统一执行入口。
    ///
    /// 权限上下文修正：只提升「主进程」并不能让主进程获得管理员权限。
    /// 因此注册表写入与快照数据库写入都在同一个已提权的提权助手进程内完成，
    /// 主进程只组织请求并等待结果，不在未提权上下文中写库。
    /// 深度项仍沿用原有白名单与 HKLM 校验逻辑，仅改由同一提权请求携带快照写入。
    /// </summary>
    public TweakRunReport ApplyWithElevation(IEnumerable<string> selectedIds, string reason)
    {
        ArgumentNullException.ThrowIfNull(selectedIds);
        var ids = selectedIds.ToList();
        if (ids.Count == 0)
        {
            return Apply(ids, reason);
        }

        // 纯用户态委托项（如系统快捷菜单磁贴）：没有注册表绑定、不需要管理员权限，
        // 只是触发一次本地操作。直接走用户态 Apply，不经过提权通道、不弹 UAC。
        // 声明式项（即使作用域是当前用户）仍按 A0.012-fix5 约定走提权助手，不受此分流影响。
        var isUserDelegated = ids.All(id =>
            _catalog.Find(id) is { Binding: null, RequiresElevation: false, Apply: not null });
        if (isUserDelegated)
        {
            return Apply(ids, reason);
        }

        if (_elevated is null || !_elevated.IsAvailable)
        {
            return new TweakRunReport(
                Guid.Empty,
                [new TweakExecutionResult(ids[0], false, "提权通道不可用：需要管理员权限，或提权助手缺失。")],
                false);
        }

        var preflight = _catalog.Preflight(ids);
        if (!preflight.IsValid)
        {
            // 预检不通过时直接返回错误，绝不退回主进程直接执行（未提权写入）。
            var blocked = preflight.Errors
                .Select((message, index) => new TweakExecutionResult($"preflight-{index}", false, message))
                .ToList();
            return new TweakRunReport(Guid.Empty, blocked, false);
        }

        var ordered = _catalog.ResolveExecutionOrder(ids);

        // 非声明式项没有可校验的注册表路径，无法交给提权助手执行；
        // 不再退回主进程（未提权）写入，直接报告不可用。
        if (ordered.Any(t => t.Binding is null))
        {
            return new TweakRunReport(
                Guid.Empty,
                [new TweakExecutionResult(ids[0], false, "该项暂不支持通过管理员权限执行。")],
                false);
        }

        var priors = ordered.ToDictionary(t => t.Id, t => ReadPriorValues(t), StringComparer.Ordinal);
        var changes = new List<ElevatedChange>();
        foreach (var tweak in ordered)
        {
            var bindings = tweak.AllBindings;
            var prior = priors[tweak.Id];
            for (var i = 0; i < bindings.Count; i++)
            {
                changes.Add(new ElevatedChange(
                    tweak.Id,
                    bindings[i].RelativePath,
                    bindings[i].Name,
                    bindings[i].Hive,
                    bindings[i].Target,
                    prior[i]));
            }
        }

        var snapshotId = Guid.NewGuid();
        var request = new ElevatedRequest(
            HandshakeValidator.CreateNonce(),
            changes,
            ElevatedRequest.ApplyOperation)
        {
            SnapshotDatabasePath = _snapshotStore.DatabasePath,
            SnapshotId = snapshotId,
            SnapshotReason = reason,
        };

        var response = _elevated.Execute(request);
        var results = MapElevatedResults(changes.Select(c => c.TweakId).ToList(), response);

        if (response.SnapshotSaved == false)
        {
            results.Add(new TweakExecutionResult(
                "snapshot", false, response.SnapshotError ?? "快照数据库写入失败"));
        }

        // 内存存储没有数据库路径，提权助手无法写库：由主进程补记（不涉及文件权限）。
        if (_snapshotStore.DatabasePath is null && response.Success)
        {
            var entries = ordered
                .Where(t => results.Any(r => r.TweakId == t.Id && r.Success))
                .Select(t => CreateSnapshotEntry(t.Id, priors[t.Id]))
                .ToList();
            if (entries.Count > 0)
            {
                _snapshotStore.Save(new Snapshot(
                    snapshotId, DateTimeOffset.UtcNow, reason, entries));
            }
        }

        RefreshSnapshotConnection();

        var allOk = response.Success && results.Count > 0 && results.All(r => r.Success);
        return new TweakRunReport(snapshotId, results, allOk);
    }

    /// <summary>
    /// 优化功能页的统一单项还原入口：先取得最新未回滚的快照条目，
    /// 再把注册表还原与「快照标记为已还原」一并在已提权的助手中完成。
    /// </summary>
    public TweakRunReport RevertLatestWithElevation(string tweakId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tweakId);

        var snapshot = _snapshotStore.All().FirstOrDefault(s => s.Entries.Any(e =>
            string.Equals(e.TweakId, tweakId, StringComparison.Ordinal) && !e.IsReverted));
        if (snapshot is null)
        {
            return new TweakRunReport(
                Guid.Empty,
                [new TweakExecutionResult(tweakId, false, "没有可还原的执行记录")],
                false);
        }

        var entry = snapshot.Entries.FirstOrDefault(e =>
            string.Equals(e.TweakId, tweakId, StringComparison.Ordinal) && !e.IsReverted);
        var tweak = _catalog.Find(tweakId);
        if (entry is null || tweak is null)
        {
            return RevertTweak(snapshot.Id, tweakId);
        }

        if (tweak.Binding is null)
        {
            // 非提权的委托式项（如系统快捷菜单磁贴）没有注册表绑定，走用户态逐项还原即可；
            // 深度或机器级委托项仍不支持经由提权助手还原，保持原错误提示。
            if (!tweak.RequiresElevation && tweak.Revert is not null)
            {
                return RevertTweak(snapshot.Id, tweakId);
            }

            return new TweakRunReport(
                snapshot.Id,
                [new TweakExecutionResult(tweakId, false, "该项暂不支持通过管理员权限还原。")],
                false);
        }

        if (_elevated is null || !_elevated.IsAvailable)
        {
            return new TweakRunReport(
                snapshot.Id,
                [new TweakExecutionResult(tweakId, false, "提权通道不可用：需要管理员权限，或提权助手缺失。")],
                false);
        }

        var bindings = tweak.AllBindings;
        if (entry.AdditionalPriorValues.Count != bindings.Count - 1)
        {
            return new TweakRunReport(
                snapshot.Id,
                [new TweakExecutionResult(tweakId, false, "快照缺少附加原值，无法精确还原。")],
                false);
        }

        var changes = new List<ElevatedChange>
        {
            new(
                tweak.Id,
                bindings[0].RelativePath,
                bindings[0].Name,
                bindings[0].Hive,
                entry.PriorValue),
        };
        for (var i = 1; i < bindings.Count; i++)
        {
            changes.Add(new ElevatedChange(
                tweak.Id,
                bindings[i].RelativePath,
                bindings[i].Name,
                bindings[i].Hive,
                entry.AdditionalPriorValues[i - 1]));
        }

        var request = new ElevatedRequest(
            HandshakeValidator.CreateNonce(),
            changes,
            ElevatedRequest.RevertOperation)
        {
            SnapshotDatabasePath = _snapshotStore.DatabasePath,
            SnapshotId = snapshot.Id,
            SnapshotRevertTweakId = tweakId,
        };

        var response = _elevated.Execute(request);
        var results = MapElevatedResults([tweakId], response);

        if (response.SnapshotSaved == false)
        {
            results.Add(new TweakExecutionResult(
                "snapshot", false, response.SnapshotError ?? "快照数据库写入失败"));
        }

        // 内存存储没有数据库路径，提权助手无法写库：由主进程补记已还原。
        if (_snapshotStore.DatabasePath is null && response.Success)
        {
            var current = _snapshotStore.Get(snapshot.Id);
            if (current is not null)
            {
                _snapshotStore.Save(current.MarkReverted(tweakId));
            }
        }

        RefreshSnapshotConnection();

        var allOk = response.Success && results.Count > 0 && results.All(r => r.Success);
        return new TweakRunReport(snapshot.Id, results, allOk);
    }

    /// <summary>把提权响应映射成引擎结果；无逐项结果时按整体错误回报。</summary>
    private static List<TweakExecutionResult> MapElevatedResults(
        IReadOnlyList<string> tweakIds,
        ElevatedResponse response)
    {
        if (response.Items.Count > 0)
        {
            return response.Items
                .Select(i => new TweakExecutionResult(i.TweakId, i.Success, i.Message))
                .ToList();
        }

        return tweakIds
            .Select(id => new TweakExecutionResult(
                id, false, response.Error ?? "未获得管理员权限"))
            .ToList();
    }

    /// <summary>
    /// 提权助手在另一个进程中写入了快照数据库，主进程需要重建连接，
    /// 才能读到最新快照，避免继续复用旧连接/旧状态。
    /// </summary>
    private void RefreshSnapshotConnection()
    {
        if (_snapshotStore is SqliteSnapshotStore sqlite)
        {
            try
            {
                sqlite.Reopen();
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException
                                           or InvalidOperationException
                                           or Microsoft.Data.Sqlite.SqliteException)
            {
                // 读不到新库不应掩盖执行结果；下次启动或再次操作时会重新打开。
            }
        }
    }

    /// <summary>
    /// 按是否需要提权分组。需要提权同时要求具备声明式绑定，
    /// 否则无法通过提权侧的路径一致性校验。
    /// </summary>
    private (List<TweakDefinition> UserLevel, List<TweakDefinition> Elevated) Partition(
        IReadOnlyList<TweakDefinition> tweaks)
    {
        var userLevel = new List<TweakDefinition>();
        var elevated = new List<TweakDefinition>();

        foreach (var tweak in tweaks)
        {
            if (tweak.RequiresElevation && tweak.Binding is not null)
            {
                elevated.Add(tweak);
            }
            else
            {
                userLevel.Add(tweak);
            }
        }

        return (userLevel, elevated);
    }

    private List<TweakExecutionResult> ApplyElevated(
        IReadOnlyList<TweakDefinition> tweaks,
        IReadOnlyDictionary<string, IReadOnlyList<RawValue>> priors)
    {
        if (_elevated is null || !_elevated.IsAvailable)
        {
            return tweaks
                .Select(t => new TweakExecutionResult(
                    t.Id,
                    false,
                    "提权通道不可用：需要管理员权限，或深度项未登记到白名单。"))
                .ToList();
        }

        var changes = new List<ElevatedChange>();
        foreach (var tweak in tweaks)
        {
            var bindings = tweak.AllBindings;
            var prior = priors[tweak.Id];
            for (var i = 0; i < bindings.Count; i++)
            {
                changes.Add(new ElevatedChange(
                    tweak.Id,
                    bindings[i].RelativePath,
                    bindings[i].Name,
                    bindings[i].Hive,
                    bindings[i].Target,
                    prior[i]));
            }
        }

        var request = new ElevatedRequest(
            HandshakeValidator.CreateNonce(), changes, ElevatedRequest.ApplyOperation);

        var response = _elevated.Execute(request);

        if (!response.Success && response.Items.Count == 0)
        {
            return tweaks
                .Select(t => new TweakExecutionResult(t.Id, false, response.Error ?? "提权失败"))
                .ToList();
        }

        return response.Items
            .Select(i => new TweakExecutionResult(i.TweakId, i.Success, i.Message))
            .ToList();
    }

    private List<TweakExecutionResult> RevertElevated(
        IReadOnlyList<TweakDefinition> tweaks,
        Snapshot snapshot)
    {
        if (_elevated is null || !_elevated.IsAvailable)
        {
            return tweaks
                .Select(t => new TweakExecutionResult(
                    t.Id,
                    false,
                    "提权通道不可用，无法还原深度项。请以管理员身份重新运行。"))
                .ToList();
        }

        var changes = new List<ElevatedChange>();
        var failed = new List<TweakExecutionResult>();
        foreach (var tweak in tweaks)
        {
            var entry = snapshot.Entries.FirstOrDefault(e => e.TweakId == tweak.Id);
            if (entry is null)
            {
                continue;
            }

            var bindings = tweak.AllBindings;
            if (bindings.Count == 0 || entry.AdditionalPriorValues.Count != bindings.Count - 1)
            {
                failed.Add(new TweakExecutionResult(
                    tweak.Id, false, "快照缺少附加原值，无法精确还原。"));
                continue;
            }

            changes.Add(new ElevatedChange(
                tweak.Id,
                bindings[0].RelativePath,
                bindings[0].Name,
                bindings[0].Hive,
                entry.PriorValue));
            for (var i = 1; i < bindings.Count; i++)
            {
                changes.Add(new ElevatedChange(
                    tweak.Id,
                    bindings[i].RelativePath,
                    bindings[i].Name,
                    bindings[i].Hive,
                    entry.AdditionalPriorValues[i - 1]));
            }
        }

        if (changes.Count == 0)
        {
            return failed;
        }

        var request = new ElevatedRequest(
            HandshakeValidator.CreateNonce(), changes, ElevatedRequest.RevertOperation);

        var response = _elevated.Execute(request);

        if (!response.Success && response.Items.Count == 0)
        {
            return changes
                .Select(c => new TweakExecutionResult(c.TweakId, false, response.Error ?? "提权回滚失败"))
                .Concat(failed)
                .ToList();
        }

        return response.Items
            .Select(i => new TweakExecutionResult(i.TweakId, i.Success, i.Message))
            .Concat(failed)
            .ToList();
    }

    private static SnapshotEntry CreateSnapshotEntry(string tweakId, IReadOnlyList<RawValue> priors)
        => new(tweakId, priors[0], DateTimeOffset.UtcNow)
        {
            AdditionalPriorValues = priors.Skip(1).ToList(),
        };

    /// <summary>应用单个用户级配置项（声明式项会依次写入全部绑定）。</summary>
    private TweakResult ApplyOne(TweakDefinition tweak, IReadOnlyList<RawValue> priors)
    {
        var bindings = tweak.AllBindings;
        if (bindings.Count > 0)
        {
            var applied = 0;
            try
            {
                for (; applied < bindings.Count; applied++)
                {
                    bindings[applied].Apply(_context.UserValues);
                }

                return TweakResult.Ok();
            }
            catch (Exception ex)
            {
                // 多项写入中途失败时，尽力把已写入的前几项恢复为原值，避免留下半应用状态。
                for (var i = 0; i < applied; i++)
                {
                    try
                    {
                        bindings[i].Restore(_context.UserValues, priors[i]);
                    }
                    catch (Exception)
                    {
                        // 恢复失败的细节不覆盖原始错误。
                    }
                }

                return TweakResult.Fail(ex.Message);
            }
        }

        return tweak.Apply is null
            ? TweakResult.Fail("该项不可应用")
            : tweak.Apply(_context);
    }

    /// <summary>按原始值回滚单个用户级配置项（声明式项会还原全部绑定）。</summary>
    private TweakResult RevertOne(TweakDefinition tweak, SnapshotEntry entry)
    {
        var bindings = tweak.AllBindings;
        if (bindings.Count > 0)
        {
            if (entry.AdditionalPriorValues.Count != bindings.Count - 1)
            {
                return TweakResult.Fail("快照缺少附加原值，无法精确还原。");
            }

            try
            {
                bindings[0].Restore(_context.UserValues, entry.PriorValue);
                for (var i = 1; i < bindings.Count; i++)
                {
                    bindings[i].Restore(_context.UserValues, entry.AdditionalPriorValues[i - 1]);
                }

                return TweakResult.Ok();
            }
            catch (Exception ex)
            {
                return TweakResult.Fail(ex.Message);
            }
        }

        return tweak.Revert is null
            ? TweakResult.Fail("该项不可回滚")
            : tweak.Revert(_context, entry.PriorValue);
    }
}
