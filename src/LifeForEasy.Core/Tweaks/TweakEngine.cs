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
                var current = binding.Read(_context.UserValues);
                return binding.IsSatisfiedBy(current)
                    ? TweakState.Applied(current.ToDisplayText(), binding.TargetDisplayText)
                    : TweakState.NotApplied(current.ToDisplayText(), binding.TargetDisplayText);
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

        if (tweak.Binding is { } binding)
        {
            try
            {
                return binding.Read(_context.UserValues);
            }
            catch (InvalidOperationException)
            {
                // 读取 HKLM 失败（无权限）时视为未知，回滚将跳过该项。
                return RawValue.Missing;
            }
        }

        return RawValue.Missing;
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

        // 应用前抓全部原始值，顺序绝不能颠倒。
        var priors = ordered.ToDictionary(t => t.Id, ReadPriorValue, StringComparer.Ordinal);

        var (userLevel, elevated) = Partition(ordered);

        // 用户级项直接执行。
        foreach (var tweak in userLevel)
        {
            try
            {
                var outcome = ApplyOne(tweak);
                results.Add(new TweakExecutionResult(tweak.Id, outcome.Success, outcome.Message));

                if (outcome.Success)
                {
                    entries.Add(new SnapshotEntry(tweak.Id, priors[tweak.Id], DateTimeOffset.UtcNow));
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
                entries.Add(new SnapshotEntry(result.TweakId, priors[result.TweakId], DateTimeOffset.UtcNow));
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
                var outcome = RevertOne(tweak, entry.PriorValue);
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
        IReadOnlyDictionary<string, RawValue> priors)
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

        var changes = tweaks
            .Select(t => new ElevatedChange(
                t.Id,
                t.Binding!.RelativePath,
                t.Binding.Name,
                t.Binding.Hive,
                t.Binding.Target))
            .ToList();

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
        foreach (var tweak in tweaks)
        {
            var entry = snapshot.Entries.FirstOrDefault(e => e.TweakId == tweak.Id);
            if (entry is null)
            {
                continue;
            }

            changes.Add(new ElevatedChange(
                tweak.Id,
                tweak.Binding!.RelativePath,
                tweak.Binding.Name,
                tweak.Binding.Hive,
                entry.PriorValue));
        }

        if (changes.Count == 0)
        {
            return [];
        }

        var request = new ElevatedRequest(
            HandshakeValidator.CreateNonce(), changes, ElevatedRequest.RevertOperation);

        var response = _elevated.Execute(request);

        if (!response.Success && response.Items.Count == 0)
        {
            return changes
                .Select(c => new TweakExecutionResult(c.TweakId, false, response.Error ?? "提权回滚失败"))
                .ToList();
        }

        return response.Items
            .Select(i => new TweakExecutionResult(i.TweakId, i.Success, i.Message))
            .ToList();
    }

    /// <summary>应用单个用户级配置项。</summary>
    private TweakResult ApplyOne(TweakDefinition tweak)
    {
        if (tweak.Binding is { } binding)
        {
            binding.Apply(_context.UserValues);
            return TweakResult.Ok();
        }

        return tweak.Apply is null
            ? TweakResult.Fail("该项不可应用")
            : tweak.Apply(_context);
    }

    /// <summary>按原始值回滚单个用户级配置项。</summary>
    private TweakResult RevertOne(TweakDefinition tweak, RawValue prior)
    {
        if (tweak.Binding is { } binding)
        {
            binding.Restore(_context.UserValues, prior);
            return TweakResult.Ok();
        }

        return tweak.Revert is null
            ? TweakResult.Fail("该项不可回滚")
            : tweak.Revert(_context, prior);
    }
}