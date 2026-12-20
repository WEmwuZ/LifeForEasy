using System.Diagnostics;
using System.Text.Json;

namespace LifeForEasy.Core.Elevation;

/// <summary>
/// 从主程序侧发起提权请求。
///
/// 关键实现约束（曾出错，勿改回）：
///   要让 UAC 弹窗，必须 UseShellExecute = true 且 Verb = "runas"。
///   用 UseShellExecute = false 时 Verb 被完全忽略，进程会以当前用户权限
///   静默启动，表现为"提权毫无反应"。
///
///   UseShellExecute = true 时不能重定向标准输出，
///   因此结果改由提权助手写入结果文件，主程序轮询读取。
/// </summary>
public sealed class ElevatedLauncher
{
    private readonly string _helperPath;

    public ElevatedLauncher(string helperPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(helperPath);
        _helperPath = helperPath;
    }

    /// <summary>提权助手是否存在。</summary>
    public bool HelperAvailable => File.Exists(_helperPath);

    /// <summary>白名单中是否已有可执行的深度项。</summary>
    public static bool HasWhitelistedItems => ElevatedWhitelist.Count > 0;

    /// <summary>提权助手完整路径，便于诊断。</summary>
    public string HelperPath => _helperPath;

    /// <summary>
    /// 发起一次提权请求。失败时返回带原因的响应，不抛异常。
    /// </summary>
    public ElevatedResponse Execute(ElevatedRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!HelperAvailable)
        {
            return ElevatedResponse.Fail($"提权助手不存在：{_helperPath}");
        }

        var token = Guid.NewGuid().ToString("N");

        // 交换目录必须两侧（主程序与提权助手）都可访问。
        // Path.GetTempPath() 在受限环境下可能拒绝写入，因此优先用 LOCALAPPDATA 下的固定目录。
        var exchangeDirectory = ResolveExchangeDirectory();
        var requestFile = Path.Combine(exchangeDirectory, $"req-{token}.json");
        var responseFile = Path.Combine(exchangeDirectory, $"res-{token}.json");

        try
        {
            WriteRequest(requestFile, request);

            var startInfo = new ProcessStartInfo
            {
                FileName = _helperPath,
                Arguments = $"\"{requestFile}\" \"{responseFile}\"",
                // 这两行是 UAC 生效的前提，缺一不可。
                UseShellExecute = true,
                Verb = "runas",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return ElevatedResponse.Fail("提权进程启动失败");
            }

            // 结果由子进程写文件，这里等待文件出现而不是读 stdout。
            if (!process.WaitForExit(60_000))
            {
                TryKill(process);
                return ElevatedResponse.Fail("提权进程超时（可能用户未确认 UAC）");
            }

            var response = TryReadResponse(responseFile);
            if (response is not null)
            {
                return response;
            }

            // 进程退出了但没写结果：通常是 UAC 被取消，或助手启动即崩。
            return ElevatedResponse.Fail(
                process.ExitCode == 0
                    ? "提权进程未返回结果"
                    : $"提权进程异常退出（退出码 {process.ExitCode}），可能用户取消了 UAC");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // ERROR_CANCELLED(1223)：用户在 UAC 提示上点了"否"。
            return ElevatedResponse.Fail(
                ex.NativeErrorCode == 1223
                    ? "用户取消了提权请求"
                    : $"无法启动提权进程：{ex.Message}");
        }
        catch (Exception ex)
        {
            return ElevatedResponse.Fail($"提权调用异常：{ex.Message}");
        }
        finally
        {
            TryDelete(requestFile);
            TryDelete(responseFile);
        }
    }

    private static ElevatedResponse? TryReadResponse(string path)
    {
        // 文件可能刚创建还在写入，最多重试 10 次。
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (!File.Exists(path))
                {
                    Thread.Sleep(100);
                    continue;
                }

                var json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json))
                {
                    Thread.Sleep(100);
                    continue;
                }

                return JsonSerializer.Deserialize<ElevatedResponse>(json);
            }
            catch (IOException)
            {
                Thread.Sleep(100);
            }
            catch (JsonException)
            {
                Thread.Sleep(100);
            }
        }

        return null;
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            // 进程可能已自行退出或无权终止。
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 清理失败不影响主流程。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }

    /// <summary>
    /// 解析请求/结果交换目录。两侧进程都必须能读写，
    /// 因此放在当前用户的 LOCALAPPDATA 下而不是系统临时目录。
    /// </summary>
    private static string ResolveExchangeDirectory()
    {
        // 注意：Environment.GetFolderPath 在某些受限宿主里会返回空串，
        // 直接 Path.Combine 会抛"值为空"的 ArgumentException。
        // 因此逐个候选独立校验，任何一个可用即可。
        var candidates = new List<string>();

        var localAppData = SafeGetFolder(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            candidates.Add(Path.Combine(localAppData, "LifeForEasy", "elevation"));
        }

        var roamingAppData = SafeGetFolder(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(roamingAppData))
        {
            candidates.Add(Path.Combine(roamingAppData, "LifeForEasy", "elevation"));
        }

        var temp = SafeGetTempPath();
        if (!string.IsNullOrWhiteSpace(temp))
        {
            candidates.Add(Path.Combine(temp, "LifeForEasy", "elevation"));
        }

        // 最后兜底：程序自身目录下的子目录（打包后位于包数据区，通常可写）。
        try
        {
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "elevation"));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            // BaseDirectory 异常时忽略这一候选。
        }

        var failures = new List<string>();
        foreach (var directory in candidates)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            try
            {
                Directory.CreateDirectory(directory);

                // 必须实际写一次才能确认可写，CreateDirectory 成功不代表能写文件。
                var probe = Path.Combine(directory, $"probe-{Guid.NewGuid():N}.tmp");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);

                return directory;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                        or ArgumentException or NotSupportedException)
            {
                failures.Add($"{directory} ({ex.GetType().Name})");
            }
        }

        throw new InvalidOperationException(
            "无法创建提权交换目录，已尝试：" + string.Join("；", failures));
    }

    private static string? SafeGetFolder(Environment.SpecialFolder folder)
    {
        try
        {
            var value = Environment.GetFolderPath(folder);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception ex) when (ex is ArgumentException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static string? SafeGetTempPath()
    {
        try
        {
            var value = Path.GetTempPath();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
    }

    private static void WriteRequest(string path, ElevatedRequest request)
    {
        var signature = HandshakeValidator.Sign(
            request.Nonce,
            request.Operation,
            request.Changes,
            request.SnapshotDatabasePath,
            request.SnapshotRevertTweakId,
            request.SnapshotId,
            request.SnapshotReason);

        var payload = new
        {
            nonce = request.Nonce,
            operation = request.Operation,
            snapshotDatabasePath = request.SnapshotDatabasePath,
            snapshotId = request.SnapshotId,
            snapshotReason = request.SnapshotReason,
            snapshotRevertTweakId = request.SnapshotRevertTweakId,
            changes = request.Changes
                .Select(c => new
                {
                    tweakId = c.TweakId,
                    relativePath = c.RelativePath,
                    name = c.Name,
                    hive = c.Hive == Abstractions.RegistryHive.LocalMachine ? "hklm" : "hkcu",
                    kind = c.Value.Kind.ToString(),
                    number = c.Value.Number,
                    text = c.Value.Text,
                    priorKind = c.PriorValue?.Kind.ToString(),
                    priorNumber = c.PriorValue?.Number,
                    priorText = c.PriorValue?.Text,
                })
                .ToList(),
            signature,
        };

        File.WriteAllText(path, JsonSerializer.Serialize(payload));
    }
}
