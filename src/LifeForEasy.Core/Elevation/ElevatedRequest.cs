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
    RawValue Value,
    RawValue? PriorValue = null)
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
            priorKind = PriorValue?.Kind.ToString(),
            priorNumber = PriorValue?.Number,
            priorText = PriorValue?.Text,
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

            RawValue? prior = null;
            if (element.TryGetProperty("priorKind", out var priorKindElement)
                && priorKindElement.ValueKind == JsonValueKind.String)
            {
                var priorKindText = priorKindElement.GetString();
                if (Enum.TryParse<RawValueKind>(priorKindText, out var priorKind))
                {
                    // 区分两种情况：
                    //   priorKind 为 "Missing" 表示“应用前该值不存在”，回滚/失败恢复时必须删除它；
                    //   priorKind 缺失或为 null（回滚请求没有先验值）时保持 null。
                    prior = priorKind switch
                    {
                        RawValueKind.Missing => RawValue.Missing,
                        RawValueKind.DWord => RawValue.Dword(
                            element.TryGetProperty("priorNumber", out var pn) ? pn.GetInt32() : 0),
                        _ => RawValue.FromString(
                            element.TryGetProperty("priorText", out var pt) ? pt.GetString() ?? string.Empty : string.Empty),
                    };
                }
            }

            var hiveText = element.TryGetProperty("hive", out var h) ? h.GetString() : null;

            return new ElevatedChange(
                element.GetProperty("tweakId").GetString() ?? string.Empty,
                element.GetProperty("relativePath").GetString() ?? string.Empty,
                element.GetProperty("name").GetString() ?? string.Empty,
                string.Equals(hiveText, "hklm", StringComparison.OrdinalIgnoreCase)
                    ? RegistryHive.LocalMachine
                    : RegistryHive.CurrentUser,
                value,
                prior);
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

    /// <summary>
    /// 操作类型：仅申请管理员权限（UAC 授权确认），不写任何注册表。
    /// 供优化功能页的默认安全项在执行前统一申请管理员权限使用。
    /// </summary>
    public const string AuthorizeOperation = "authorize";

    /// <summary>
    /// 操作类型：管理员权限下采集硬件安全状态（只读，不写注册表、不写快照）。
    /// 请求必须不携带任何变更；助手以管理员身份执行一次只读探测并回传分组报告。
    /// 供硬件信息页的“申请权限”按钮使用：TPM / BitLocker 等管理接口需要管理员权限。
    /// </summary>
    public const string HardwareProbeOperation = "hardware-probe";

    /// <summary>
    /// 可选：需要在提权进程内写入的快照数据库路径。
    /// 为 null 时提权进程只写注册表；设置后，注册表写入与快照落库
    /// 都在同一个已提权进程中完成，主进程不再写库。
    /// </summary>
    public string? SnapshotDatabasePath { get; init; }

    /// <summary>可选：本次写入快照时使用的快照 Id。</summary>
    public Guid? SnapshotId { get; init; }

    /// <summary>可选：本次写入快照的原因。</summary>
    public string? SnapshotReason { get; init; }

    /// <summary>
    /// 可选：非空表示本次是「还原」操作，提权进程在注册表还原成功后，
    /// 打开 SnapshotId 对应的快照，把该配置项标记为已还原并保存。
    /// </summary>
    public string? SnapshotRevertTweakId { get; init; }

    /// <summary>参与请求的配置项 Id 列表。</summary>
    public IReadOnlyList<string> TweakIds => Changes.Select(c => c.TweakId).ToList();
}

/// <summary>提权执行结果。</summary>
public sealed record ElevatedResponse(
    bool Success,
    IReadOnlyList<ElevatedItemResult> Items,
    string? Error)
{
    /// <summary>提权进程中快照数据库是否写入成功（null 表示本次未写库）。</summary>
    public bool? SnapshotSaved { get; init; }

    /// <summary>提权进程中写库失败的原因。</summary>
    public string? SnapshotError { get; init; }

    /// <summary>
    /// 管理员权限下采集到的硬件分组报告的 JSON 传输载荷。仅
    /// <see cref="ElevatedRequest.HardwareProbeOperation"/> 返回；其它操作为 null。
    /// 成功与否以 <see cref="Success"/> 为准。载荷只含简单公共属性与 List，
    /// 由主进程转换回 HardwareReport 后再做合并与展示。
    /// </summary>
    public LifeForEasy.Core.Hardware.HardwareProbePayload? Hardware { get; init; }

    /// <summary>
    /// 管理员硬件采集的整体状态码（<see cref="LifeForEasy.Core.Hardware.HardwareCollectionStatus"/> 的字符串形式）。
    /// 仅 <see cref="ElevatedRequest.HardwareProbeOperation"/> 返回；旧版助手无此字段时为 null。
    /// 用于主进程区分权限不足、组件缺失、查询失败等，不依赖底层异常文本。
    /// </summary>
    public string? HardwareStatus { get; init; }

    /// <summary>
    /// 管理员硬件采集失败时的可读分类文本（例如“组件不可用 / 权限不足 / 查询失败 / 采集失败”），
    /// 不包含底层异常详情；详情仅写入提权进程 stderr 诊断日志。
    /// 仅 <see cref="ElevatedRequest.HardwareProbeOperation"/> 失败时可能有值，旧版助手为 null。
    /// </summary>
    public string? HardwareError { get; init; }

    /// <summary>构造失败响应。</summary>
    public static ElevatedResponse Fail(string error)
        => new(false, [], error);

    /// <summary>构造成功响应。</summary>
    public static ElevatedResponse Ok(IReadOnlyList<ElevatedItemResult> items)
        => new(items.All(i => i.Success), items, null);
}

/// <summary>单个配置项的执行结果。</summary>
public sealed record ElevatedItemResult(string TweakId, bool Success, string? Message);
