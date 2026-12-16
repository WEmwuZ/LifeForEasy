using System.Text.Json;
using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;

namespace LifeForEasy.Elevated;

/// <summary>
/// 提权助手。以管理员身份运行，但只能对白名单内登记的注册表位置写入。
///
/// 安全边界（刻意保持僵化）：
///   - 只接受请求文件路径与结果文件路径两个参数；
///   - 校验 HMAC 签名，防篡改；
///   - nonce 一次性，防重放；
///   - 每个 TweakId 必须在编译期白名单内；
///   - 每项的根键/路径/名称必须与白名单逐字段一致；
///   - 只做注册表写入，不执行任何外部 exe、不调用 PowerShell、不加载脚本。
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
            response = ElevatedResponse.Fail($"未预期的异常：{ex.Message}");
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
        ElevatedRequest? request;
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
                root.GetProperty("operation").GetString() ?? string.Empty);

            signature = root.GetProperty("signature").GetString() ?? string.Empty;
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (ElevatedResponse.Fail($"请求解析失败：{ex.Message}"), 3);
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
                request.Nonce, request.Operation, request.Changes, signature))
        {
            return (ElevatedResponse.Fail("签名校验失败"), 4);
        }

        if (request.Operation is not (ElevatedRequest.ApplyOperation or ElevatedRequest.RevertOperation))
        {
            return (ElevatedResponse.Fail($"不支持的操作：{request.Operation}"), 4);
        }

        if (request.Changes.Count == 0)
        {
            return (ElevatedResponse.Fail("请求未包含任何变更"), 4);
        }

        // 白名单 + 路径一致性校验。任一不符就整体拒绝，不做部分执行。
        foreach (var change in request.Changes)
        {
            if (!ElevatedWhitelist.Contains(change.TweakId))
            {
                return (ElevatedResponse.Fail($"配置项不在提权白名单内：{change.TweakId}"), 4);
            }

            if (!ElevatedWhitelist.Matches(
                    change.TweakId, change.Hive, change.RelativePath, change.Name))
            {
                return (ElevatedResponse.Fail(
                    $"请求的注册表位置与白名单登记不一致：{change.TweakId} "
                    + $"({change.RelativePath}\\{change.Name})"), 4);
            }

            if (change.Hive != RegistryHive.LocalMachine)
            {
                return (ElevatedResponse.Fail(
                    $"提权请求只允许操作 HKLM，收到 {change.Hive}：{change.TweakId}"), 4);
            }
        }

        // 执行。逐项汇总，单项失败不影响其他项。
        var store = new RegistryUserValueStore();
        var results = new List<ElevatedItemResult>();

        foreach (var change in request.Changes)
        {
            try
            {
                store.SetRaw(change.Hive, change.RelativePath, change.Name, change.Value);
                results.Add(new ElevatedItemResult(change.TweakId, true, null));
            }
            catch (Exception ex)
            {
                results.Add(new ElevatedItemResult(change.TweakId, false, ex.Message));
            }
        }

        var ok = ElevatedResponse.Ok(results);
        return (ok, ok.Success ? 0 : 4);
    }
}