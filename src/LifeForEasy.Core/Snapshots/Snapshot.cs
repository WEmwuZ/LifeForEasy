using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Snapshots;

/// <summary>
/// 单个配置项的变更记录。
/// PriorValue 保存应用前的完整原始值（含类型），回滚据此精确还原，
/// 不再写死默认值。
/// </summary>
public sealed record SnapshotEntry(
    string TweakId,
    RawValue PriorValue,
    DateTimeOffset AppliedAt)
{
    /// <summary>是否已被回滚过。防止同一快照重复回滚。</summary>
    public bool IsReverted { get; init; }
}

/// <summary>一次批量操作的快照。</summary>
public sealed record Snapshot(
    Guid Id,
    DateTimeOffset CreatedAt,
    string Reason,
    IReadOnlyList<SnapshotEntry> Entries)
{
    /// <summary>是否包含可回滚的项。</summary>
    public bool HasEntries => Entries.Count > 0;

    /// <summary>是否已全部回滚。</summary>
    public bool IsFullyReverted => Entries.Count > 0 && Entries.All(e => e.IsReverted);

    /// <summary>回滚顺序：按应用时间倒序。</summary>
    public IReadOnlyList<SnapshotEntry> RevertOrder
        => Entries.OrderByDescending(e => e.AppliedAt).ToList();

    /// <summary>标记某个条目已回滚，返回新快照。</summary>
    public Snapshot MarkReverted(string tweakId)
        => this with
        {
            Entries = Entries
                .Select(e => e.TweakId == tweakId ? e with { IsReverted = true } : e)
                .ToList(),
        };
}