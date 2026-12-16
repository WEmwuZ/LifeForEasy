using System.Text.Json;
using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Elevation;

/// <summary>
/// 提权请求中的单项操作。
/// 回滚时携带 PriorValue，提权侧据此精确还原，而不是写死默认值。
/// </summary>
public sealed record ElevatedChange(
    string TweakId,
    string RelativePath,
    string Name,
    RegistryHive Hive,
    RawValue Value)
{
    /// <summary>转成 JSON 节点。</summary>
    public string ToJson()
        => JsonSerializer.Serialize(new
        {
            tweakId = TweakId,
            relativePath = RelativePath,
            name = Name,
            hive = Hive == RegistryHive.LocalMachine ? "hklm" : "hkcu",
            kind = Value.Kind.ToString(),
            number = Value.Number,
            text = Value.Text,
        });

    /// <summary>从 JSON 节点还原。字段缺失时返回 null。</summary>
    public static ElevatedChange? FromJson(JsonElement element)
    {
        try
        {
            var kindText = element.GetProperty("kind").GetString() ?? "Missing";
            var kind = Enum.TryParse<RawValueKind>(kindText, out var parsed)
                ? parsed
                : RawValueKind.Missing;

            var value = kind switch
            {
                RawValueKind.DWord => RawValue.Dword(
                    element.TryGetProperty("number", out var n) ? n.GetInt32() : 0),
                RawValueKind.String => RawValue.FromString(
                    element.TryGetProperty("text", out var t) ? t.GetString() ?? string.Empty : string.Empty),
                _ => RawValue.Missing,
            };

            var hiveText = element.TryGetProperty("hive", out var h) ? h.GetString() : null;

            return new ElevatedChange(
                element.GetProperty("tweakId").GetString() ?? string.Empty,
                element.GetProperty("relativePath").GetString() ?? string.Empty,
                element.GetProperty("name").GetString() ?? string.Empty,
                string.Equals(hiveText, "hklm", StringComparison.OrdinalIgnoreCase)
                    ? RegistryHive.LocalMachine
                    : RegistryHive.CurrentUser,
                value);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// 提权请求。字段刻意保持最小：只允许对白名单内的配置项执行注册表写入，
/// 不接受任意命令、路径或脚本。
/// </summary>
public sealed record ElevatedRequest(
    string Nonce,
    IReadOnlyList<ElevatedChange> Changes,
    string Operation)
{
    /// <summary>操作类型：应用。</summary>
    public const string ApplyOperation = "apply";

    /// <summary>操作类型：回滚。</summary>
    public const string RevertOperation = "revert";

    /// <summary>参与请求的配置项 Id 列表。</summary>
    public IReadOnlyList<string> TweakIds => Changes.Select(c => c.TweakId).ToList();
}

/// <summary>提权执行结果。</summary>
public sealed record ElevatedResponse(
    bool Success,
    IReadOnlyList<ElevatedItemResult> Items,
    string? Error)
{
    /// <summary>构造失败响应。</summary>
    public static ElevatedResponse Fail(string error)
        => new(false, [], error);

    /// <summary>构造成功响应。</summary>
    public static ElevatedResponse Ok(IReadOnlyList<ElevatedItemResult> items)
        => new(items.All(i => i.Success), items, null);
}

/// <summary>单个配置项的执行结果。</summary>
public sealed record ElevatedItemResult(string TweakId, bool Success, string? Message);