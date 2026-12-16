namespace LifeForEasy.Core.Abstractions;

/// <summary>原始值类型。回滚必须知道原始类型，否则无法精确还原。</summary>
public enum RawValueKind
{
    /// <summary>值不存在。</summary>
    Missing = 0,

    /// <summary>DWORD 整数。</summary>
    DWord = 1,

    /// <summary>字符串。</summary>
    String = 2,

    /// <summary>可扩充字符串（REG_EXPAND_SZ）。</summary>
    ExpandString = 3,
}

/// <summary>
/// 配置项的原始值。回滚时按此结构精确还原，而不是写死默认值。
/// 这是"回滚不破坏用户原有设置"的基础。
/// </summary>
public sealed record RawValue(RawValueKind Kind, string? Text, int? Number)
{
    /// <summary>值不存在。</summary>
    public static RawValue Missing { get; } = new(RawValueKind.Missing, null, null);

    /// <summary>构造 DWORD 值。</summary>
    public static RawValue Dword(int value) => new(RawValueKind.DWord, null, value);

    /// <summary>构造字符串值。</summary>
    public static RawValue FromString(string value) => new(RawValueKind.String, value, null);

    /// <summary>是否存在。</summary>
    public bool Exists => Kind != RawValueKind.Missing;

    /// <summary>以 DWORD 读取，类型不符返回 null。</summary>
    public int? AsInt() => Kind == RawValueKind.DWord ? Number : null;

    /// <summary>以字符串读取。</summary>
    public string? AsString() => Kind is RawValueKind.String or RawValueKind.ExpandString ? Text : null;

    /// <summary>转成 JSON，用于快照持久化。</summary>
    public string ToJson()
        => Kind switch
        {
            RawValueKind.Missing => "{\"kind\":\"missing\"}",
            RawValueKind.DWord => $"{{\"kind\":\"dword\",\"number\":{Number}}}",
            _ => $"{{\"kind\":\"string\",\"text\":{System.Text.Json.JsonSerializer.Serialize(Text)}}}",
        };

    /// <summary>从 JSON 还原。数据损坏时返回 Missing，避免回滚写坏值。</summary>
    public static RawValue FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Missing;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("kind", out var kindElement))
            {
                return Missing;
            }

            return kindElement.GetString() switch
            {
                "dword" => Dword(root.GetProperty("number").GetInt32()),
                "string" => FromString(root.GetProperty("text").GetString() ?? string.Empty),
                _ => Missing,
            };
        }
        catch (System.Text.Json.JsonException)
        {
            return Missing;
        }
        catch (KeyNotFoundException)
        {
            return Missing;
        }
    }

    /// <summary>用于界面展示的文本。</summary>
    public string ToDisplayText() => Kind switch
    {
        RawValueKind.Missing => "未设置",
        RawValueKind.DWord => Number?.ToString() ?? "—",
        _ => Text ?? string.Empty,
    };
}