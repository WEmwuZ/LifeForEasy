using System.Text.Json;
using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Hardware;
using LifeForEasy.Core.Snapshots;

namespace LifeForEasy.Elevated;

/// <summary>
/// 提权助手。以管理员身份运行，负责「写注册表 + 写快照数据库」。
///
/// 安全边界（刻意保持僵化）：
///   - 只接受请求文件路径与结果文件路径两个参数；
///   - 校验 HMAC 签名，防篡改；
///   - nonce 一次性，防重放；
///   - 深度项必须在编译期白名单内，默认项必须在默认白名单内；
///   - 每项的根键/路径/名称必须与白名单逐字段一致；
///   - 只做注册表写入与快照库写入，不执行任何外部 exe、不调用 PowerShell、不加载脚本。
///
/// 为什么快照库也在这里写：权限不足的真实原因是「提权只提升了发起请求的进程」，
/// 主进程仍未提权。把默认项的注册表写入与快照落库统一放在本进程（已提权）内完成，
/// 才能保证授权成功后真正写成功。
///
/// 为什么结果写文件而不是 stdout：主程序需要 UseShellExecute + runas 才能弹 UAC，
/// 而该模式无法重定向标准输出，所以双发通过文件交接。
/// </summary>
public static class Program
{
    private static readonly HashSet<string> UsedNonces = new(StringComparer.Ordinal);

    /// <summary>程序入口。</summary>
    public static int Main(string[] args)
    {
        if (args.Length is not (1 or 2))
        {
            Console.Error.WriteLine("用法: LifeForEasy.Elevated.exe <request.json> [response.json]");
            return 2;
        }

        var requestPath = args[0];
        var responsePath = args.Length == 2 ? args[1] : null;

        ElevatedResponse response;
        int exitCode;

        try
        {
            (response, exitCode) = Run(requestPath);
        }
        catch (Exception ex)
        {
            // 底层异常详情只写 stderr 供诊断，不放进返回给主进程的 Error 文本（UI 不直出异常消息）。
            Console.Error.WriteLine($"[Elevated] 未预期异常：{ex}");
            response = ElevatedResponse.Fail("提权助手发生未预期的内部错误");
            exitCode = 5;
        }

        // 双通道输出：写结果文件（主程序读）并输出到 stdout（便于手动调试）。
        var json = JsonSerializer.Serialize(response);
        if (!string.IsNullOrWhiteSpace(responsePath))
        {
            try
            {
                File.WriteAllText(responsePath, json);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"写入结果文件失败：{ex.Message}");
            }
        }

        Console.WriteLine(json);
        return exitCode;
    }

    private static (ElevatedResponse Response, int ExitCode) Run(string requestPath)
    {
        ElevatedRequest request;
        string signature;

        try
        {
            var json = File.ReadAllText(requestPath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var changes = new List<ElevatedChange>();
            foreach (var element in root.GetProperty("changes").EnumerateArray())
            {
                var change = ElevatedChange.FromJson(element);
                if (change is not null)
                {
                    changes.Add(change);
                }
            }

            request = new ElevatedRequest(
                root.GetProperty("nonce").GetString() ?? string.Empty,
                changes,
                root.GetProperty("operation").GetString() ?? string.Empty)
            {
                SnapshotDatabasePath = root.TryGetProperty("snapshotDatabasePath", out var dbPath)
                    ? dbPath.GetString()
                    : null,
                SnapshotId = root.TryGetProperty("snapshotId", out var sid) && sid.ValueKind == JsonValueKind.String
                    ? Guid.TryParse(sid.GetString(), out var parsedId) ? parsedId : null
                    : null,
                SnapshotReason = root.TryGetProperty("snapshotReason", out var reason)
                    ? reason.GetString()
                    : null,
                SnapshotRevertTweakId = root.TryGetProperty("snapshotRevertTweakId", out var revert)
                    ? revert.GetString()
                    : null,
            };

            signature = root.GetProperty("signature").GetString() ?? string.Empty;
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[Elevated] 请求解析失败：{ex}");
            return (ElevatedResponse.Fail("请求文件格式无效或无法读取"), 3);
        }

        return Handle(request, signature);
    }

    private static (ElevatedResponse Response, int ExitCode) Handle(
        ElevatedRequest request,
        string signature)
    {
        if (string.IsNullOrWhiteSpace(request.Nonce))
        {
            return (ElevatedResponse.Fail("缺少 nonce"), 4);
        }

        // 防重放：同一 nonce 只允许使用一次。
        if (!UsedNonces.Add(request.Nonce))
        {
            return (ElevatedResponse.Fail("nonce 已被使用（可能的重放攻击）"), 4);
        }

        if (!HandshakeValidator.VerifySignature(
                request.Nonce,
                request.Operation,
                request.Changes,
                signature,
                request.SnapshotDatabasePath,
                request.SnapshotRevertTweakId,
                request.SnapshotId,
                request.SnapshotReason))
        {
            return (ElevatedResponse.Fail("签名校验失败"), 4);
        }

        if (request.Operation is not (ElevatedRequest.ApplyOperation
            or ElevatedRequest.RevertOperation
            or ElevatedRequest.AuthorizeOperation
            or ElevatedRequest.HardwareProbeOperation))
        {
            return (ElevatedResponse.Fail($"不支持的操作：{request.Operation}"), 4);
        }

        // 仅授权确认：不携带变更、不写注册表，只返回已获得管理员权限。
        if (request.Operation == ElevatedRequest.AuthorizeOperation)
        {
            if (request.Changes.Count != 0)
            {
                return (ElevatedResponse.Fail("授权请求不应包含变更"), 4);
            }

            var authorized = ElevatedResponse.Ok([]);
            return (authorized, 0);
        }

        // 管理员权限下的只读硬件采集：不写注册表、不写快照，只回传分组报告。
        // 用于读取 TPM / BitLocker 等仅管理员可访问的管理接口。
        if (request.Operation == ElevatedRequest.HardwareProbeOperation)
        {
            if (request.Changes.Count != 0)
            {
                return (ElevatedResponse.Fail("硬件采集请求不应包含变更"), 4);
            }

            return ProbeHardwareAsAdmin();
        }

        if (request.Changes.Count == 0)
        {
            return (ElevatedResponse.Fail("请求未包含任何变更"), 4);
        }

        // 快照数据库路径必须先通过用户目录白名单校验，再进入文件写入。
        if (!string.IsNullOrWhiteSpace(request.SnapshotDatabasePath)
            && !WritableDatabasePath.IsAllowedUserDatabasePath(request.SnapshotDatabasePath))
        {
            return (ElevatedResponse.Fail(
                $"拒绝写入未授权的快照数据库路径：{request.SnapshotDatabasePath}"), 4);
        }

        // 白名单 + 路径一致性校验。任一不符就整体拒绝，不做部分执行。
        foreach (var change in request.Changes)
        {
            if (!ValidateChange(change, out var error))
            {
                return (ElevatedResponse.Fail(error!), 4);
            }
        }

        // 执行注册表写入。按配置项分组：同一条目的多个值（如完整右键菜单的两个 CLSID）
        // 作为一个整体执行，中途失败时尽力恢复本次已写入的值，避免留下半应用状态；
        // 单项（组）失败不影响其他配置项。
        var store = new RegistryUserValueStore();
        var results = new List<ElevatedItemResult>();

        foreach (var group in request.Changes.GroupBy(c => c.TweakId, StringComparer.Ordinal))
        {
            var applied = new List<ElevatedChange>();
            try
            {
                foreach (var change in group)
                {
                    store.SetRaw(change.Hive, change.RelativePath, change.Name, change.Value);
                    applied.Add(change);
                }

                results.Add(new ElevatedItemResult(group.Key, true, null));
            }
            catch (Exception ex)
            {
                // 仅“应用”请求带有每个值的应用前原值，可用于把已写入的部分恢复回去；
                // 回滚请求的 PriorValue 为空（Value 才是要还原的原值），部分失败无需恢复，
                // 再次回滚时逐值写回是幂等的。
                if (request.Operation == ElevatedRequest.ApplyOperation)
                {
                    foreach (var done in applied)
                    {
                        if (done.PriorValue is null)
                        {
                            continue;
                        }

                        try
                        {
                            store.SetRaw(done.Hive, done.RelativePath, done.Name, done.PriorValue);
                        }
                        catch (Exception)
                        {
                            // 恢复失败不覆盖原始错误；失败项不会写入成功快照。
                        }
                    }
                }

                results.Add(new ElevatedItemResult(group.Key, false, ex.Message));
            }
        }

        // 快照落库也在本提权进程内完成：权限与注册表写入同源，不会再因主进程未提权而失败。
        bool? snapshotSaved = null;
        string? snapshotError = null;
        if (!string.IsNullOrWhiteSpace(request.SnapshotDatabasePath))
        {
            (snapshotSaved, snapshotError) = WriteSnapshot(request, results);
        }

        var allItemsOk = results.All(r => r.Success);
        if (snapshotSaved == false)
        {
            return (new ElevatedResponse(
                false,
                results,
                snapshotError ?? "快照写入失败")
            {
                SnapshotSaved = false,
                SnapshotError = snapshotError,
            }, 4);
        }

        var ok = ElevatedResponse.Ok(results) with
        {
            SnapshotSaved = snapshotSaved,
            SnapshotError = snapshotError,
        };
        return (ok, ok.Success ? 0 : 4);
    }

    /// <summary>
    /// 以已提权的助手进程身份执行一次只读硬件探测，返回统一分组报告。
    /// 采集过程抛异常时返回失败响应与原因，不写任何文件。
    /// </summary>
    private static (ElevatedResponse Response, int ExitCode) ProbeHardwareAsAdmin()
    {
        try
        {
            var report = ElevatedHardwareProbe.Collect();
            // 用只含简单公共属性与 List 的传输载荷，避免 record/init/IReadOnlyList
            // 在 System.Text.Json 默认选项下往返不稳定，确保主进程能拿到完整报告。
            var payload = HardwareProbePayload.FromReport(report);
            var ok = new ElevatedResponse(true, [], null)
            {
                Hardware = payload,
                HardwareStatus = report.CollectionStatus.ToString(),
            };
            return (ok, 0);
        }
        catch (Exception ex)
        {
            // 根因可能包括：System.Management 程序集缺失/加载失败（组件不可用）、
            // 权限仍不足、或 WMI 查询失败等。异常详情写 stderr 供诊断，返回给主进程的
            // 只有明确状态码与分类文本，不把底层异常消息透传到页面。
            Console.Error.WriteLine($"[Elevated] 管理员权限硬件采集失败：{ex}");
            var status = HardwareCollectionStatusRules.ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.Failed;
            }

            var failed = new ElevatedResponse(false, [], null)
            {
                HardwareStatus = status.ToString(),
                HardwareError = HardwareCollectionStatusRules.ToFieldText(status),
            };
            return (failed, 4);
        }
    }

    private static bool ValidateChange(ElevatedChange change, out string? error)
    {
        if (ElevatedWhitelist.Contains(change.TweakId))
        {
            // 深度项：保持原有白名单校验（仅 HKLM + 路径逐字段一致）。
            if (!ElevatedWhitelist.Matches(change.TweakId, change.Hive, change.RelativePath, change.Name))
            {
                error = $"请求的注册表位置与白名单登记不一致：{change.TweakId} "
                        + $"({change.RelativePath}\\{change.Name})";
                return false;
            }

            if (change.Hive != RegistryHive.LocalMachine)
            {
                error = $"提权请求只允许操作 HKLM，收到 {change.Hive}：{change.TweakId}";
                return false;
            }

            error = null;
            return true;
        }

        if (DefaultTweakWhitelist.Contains(change.TweakId))
        {
            // 默认项：必须与目录登记的 Hive / 路径 / 名称逐字段一致。
            if (!DefaultTweakWhitelist.Matches(change.TweakId, change.Hive, change.RelativePath, change.Name))
            {
                error = $"请求的注册表位置与默认项登记不一致：{change.TweakId} "
                        + $"({change.RelativePath}\\{change.Name})";
                return false;
            }

            error = null;
            return true;
        }

        error = $"配置项不在提权白名单内：{change.TweakId}";
        return false;
    }

    private static (bool? Saved, string? Error) WriteSnapshot(
        ElevatedRequest request,
        IReadOnlyList<ElevatedItemResult> results)
    {
        var dbPath = request.SnapshotDatabasePath!;

        try
        {
            using var snapshotStore = new SqliteSnapshotStore(dbPath);

            if (!string.IsNullOrWhiteSpace(request.SnapshotRevertTweakId))
            {
                // 还原：把该项标记为已还原，不改动其它条目。
                var revertId = request.SnapshotRevertTweakId!;
                var succeeded = results.Any(r =>
                    string.Equals(r.TweakId, revertId, StringComparison.Ordinal) && r.Success);
                if (!succeeded)
                {
                    return (false, "注册表还原未成功，快照未标记为已还原");
                }

                var snapshotId = request.SnapshotId ?? Guid.Empty;
                var snapshot = snapshotStore.Get(snapshotId);
                if (snapshot is null)
                {
                    return (false, "快照不存在，无法标记为已还原");
                }

                snapshotStore.Save(snapshot.MarkReverted(revertId));
                return (true, null);
            }

            // 执行：把本次成功应用的项保存为一条新快照（应用前原始值）。
            // 同一条目可能对应多个注册表值（多值绑定），必须按 TweakId 聚合成一条 SnapshotEntry：
            // 第一个变更的原值为主原值，其余为附加原值（顺序与绑定声明顺序一致）。
            // 否则同一快照内会出现重复 TweakId 行，既触发主键冲突又会丢失主原值。
            var entries = new List<SnapshotEntry>();
            foreach (var group in request.Changes.GroupBy(c => c.TweakId, StringComparer.Ordinal))
            {
                var succeeded = results.Any(r =>
                    string.Equals(r.TweakId, group.Key, StringComparison.Ordinal) && r.Success);
                if (!succeeded)
                {
                    continue;
                }

                var groupChanges = group.ToList();
                entries.Add(new SnapshotEntry(
                    group.Key,
                    groupChanges[0].PriorValue ?? RawValue.Missing,
                    DateTimeOffset.UtcNow)
                {
                    AdditionalPriorValues = groupChanges
                        .Skip(1)
                        .Select(c => c.PriorValue ?? RawValue.Missing)
                        .ToList(),
                });
            }

            if (entries.Count == 0)
            {
                return (true, null);
            }

            var id = request.SnapshotId is { } provided && provided != Guid.Empty
                ? provided
                : Guid.NewGuid();
            var created = new Snapshot(
                id,
                DateTimeOffset.UtcNow,
                request.SnapshotReason ?? "optimize-tile",
                entries);

            // 同一快照 Id 可能包含多次单项执行：合并而不是覆盖，避免抹掉其他项的原始值。
            var existing = snapshotStore.Get(id);
            if (existing is not null)
            {
                var merged = existing.Entries.ToList();
                foreach (var entry in entries)
                {
                    merged.RemoveAll(e => string.Equals(e.TweakId, entry.TweakId, StringComparison.Ordinal));
                    merged.Add(entry);
                }

                created = created with { Entries = merged };
            }

            snapshotStore.Save(created);
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or InvalidOperationException
                                       or Microsoft.Data.Sqlite.SqliteException
                                       or ArgumentException)
        {
            return (false, $"写入快照数据库失败：{ex.Message}");
        }
    }
}
