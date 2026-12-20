using LifeForEasy.Core.Abstractions;
using System.Text.Json;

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

    /// <summary>
    /// 附加绑定的原始值，顺序与 TweakDefinition.AdditionalBindings 一致。
    /// 单值项为空列表；旧版本写入的快照反序列化后同样为空列表。
    /// </summary>
    public IReadOnlyList<RawValue> AdditionalPriorValues { get; init; } = [];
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

    /// <summary>序列化为 JSON，供提权进程在管理员上下文中写库使用。</summary>
    public string ToJson()
    {
        var document = new SnapshotDocument(
            Id,
            CreatedAt,
            Reason,
            Entries
                .Select(e => new SnapshotEntryDocument(
                    e.TweakId,
                    e.PriorValue.ToJson(),
                    e.AppliedAt,
                    e.IsReverted,
                    e.AdditionalPriorValues.Count == 0
                        ? null
                        : SerializeRawValues(e.AdditionalPriorValues)))
                .ToList());
        return JsonSerializer.Serialize(document);
    }

    /// <summary>把一组原始值序列化为 JSON 字符串数组，供快照持久化使用。</summary>
    internal static string SerializeRawValues(IReadOnlyList<RawValue> values)
        => JsonSerializer.Serialize(values.Select(v => v.ToJson()).ToList());

    /// <summary>从 JSON 字符串数组还原一组原始值；缺失或损坏时返回空列表。</summary>
    internal static IReadOnlyList<RawValue> ParseRawValues(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<string>>(json);
            return items is null ? [] : items.Select(RawValue.FromJson).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>从 JSON 还原。内容损坏时返回 null。</summary>
    public static Snapshot? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var document = JsonSerializer.Deserialize<SnapshotDocument>(json);
            if (document is null || document.Id == Guid.Empty)
            {
                return null;
            }

            var entries = (document.Entries ?? [])
                .Select(e => new SnapshotEntry(
                    e.TweakId ?? string.Empty,
                    RawValue.FromJson(e.PriorJson),
                    e.AppliedAt)
                {
                    IsReverted = e.IsReverted,
                    AdditionalPriorValues = ParseRawValues(e.AdditionalPriorJson),
                })
                .ToList();

            return new Snapshot(
                document.Id,
                document.CreatedAt,
                document.Reason ?? string.Empty,
                entries);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>快照 JSON 载体。字段与数据库结构无关，仅用于跨进程传递。</summary>
internal sealed record SnapshotDocument(
    Guid Id,
    DateTimeOffset CreatedAt,
    string? Reason,
    List<SnapshotEntryDocument>? Entries);

/// <summary>快照条目的 JSON 载体。</summary>
internal sealed record SnapshotEntryDocument(
    string? TweakId,
    string? PriorJson,
    DateTimeOffset AppliedAt,
    bool IsReverted,
    string? AdditionalPriorJson = null);
