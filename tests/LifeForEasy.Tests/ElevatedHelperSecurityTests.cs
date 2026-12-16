using System.Text.Json;
using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 提权助手的安全防线测试。
///
/// 这些用例回答一个具体问题：即使攻击者能让 Elevated.exe 运行，
/// 它能否被诱导去写任意注册表位置？答案必须是"不能"。
/// </summary>
public sealed class ElevatedHelperSecurityTests
{
    [Fact]
    public void 白名单登记的路径不能被替换为自启动位置()
    {
        var entry = ElevatedWhitelist.Find("DeepSystem.LimitDiagnosticData")!;

        // 攻击者想借这个 Id 往 Run 键写自启动项。
        const string evilPath =
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

        Assert.False(ElevatedWhitelist.Matches(
            entry.TweakId, RegistryHive.LocalMachine, evilPath, entry.Name));
    }

    [Fact]
    public void 白名单登记的名称不能被替换()
    {
        var entry = ElevatedWhitelist.Find("DeepSystem.DisableWebSearchInStart")!;

        // 同一路径下换个值名，试图改动其他策略。
        Assert.False(ElevatedWhitelist.Matches(
            entry.TweakId, entry.Hive, entry.RelativePath, "AllowCortana"));
    }

    [Fact]
    public void 深度项不能被降级为HKCU绕过提权校验()
    {
        var entry = ElevatedWhitelist.Find("DeepSystem.LimitDiagnosticData")!;

        // 把 Hive 改成 HKCU 试图绕过"只允许 HKLM"的检查。
        Assert.False(ElevatedWhitelist.Matches(
            entry.TweakId, RegistryHive.CurrentUser, entry.RelativePath, entry.Name));
    }

    [Fact]
    public void 未登记的TweakId一律拒绝()
    {
        foreach (var id in new[]
                 {
                     "Evil.Backdoor",
                     "Explorer.ShowFileExtensions",   // 安全区项不应能走提权
                     "DeepSystem.NotExist",
                     "",
                 })
        {
            Assert.False(ElevatedWhitelist.Contains(id));
            Assert.Null(ElevatedWhitelist.Find(id));
        }
    }

    [Fact]
    public void 白名单只包含深度区配置项()
    {
        var catalog = Core.Tweaks.BuiltIn.BuiltInCatalog.Create();
        var deepIds = catalog.All
            .Where(t => t.Risk == Core.Tweaks.RiskLevel.Deep)
            .Select(t => t.Id)
            .ToHashSet(StringComparer.Ordinal);

        // 白名单内容必须与"深度区配置项"一致，不多不少。
        Assert.All(ElevatedWhitelist.Ids, id => Assert.Contains(id, deepIds));
    }

    [Fact]
    public void 篡改请求中任意一项都应导致签名失败()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var original = new[]
        {
            new ElevatedChange(
                "DeepSystem.LimitDiagnosticData",
                @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
                "AllowTelemetry",
                RegistryHive.LocalMachine,
                RawValue.Dword(1)),
        };

        var signature = HandshakeValidator.Sign(nonce, "apply", original);

        // 逐字段篡改，每种都必须失败。
        var attacks = new[]
        {
            original[0] with { RelativePath = @"SOFTWARE\Evil" },
            original[0] with { Name = "Evil" },
            original[0] with { Hive = RegistryHive.CurrentUser },
            original[0] with { Value = RawValue.Dword(0) },
            original[0] with { TweakId = "Evil.Id" },
        };

        foreach (var attack in attacks)
        {
            Assert.False(HandshakeValidator.VerifySignature(
                nonce, "apply", [attack], signature));
        }
    }

    [Fact]
    public void 请求序列化后签名仍可校验()
    {
        // 验证 JSON 往返不破坏签名：提权侧解析后必须能通过校验。
        var nonce = HandshakeValidator.CreateNonce();
        var change = new ElevatedChange(
            "DeepSystem.DisableWebSearchInStart",
            @"SOFTWARE\Policies\Microsoft\Windows\Windows Search",
            "ConnectedSearchUseWeb",
            RegistryHive.LocalMachine,
            RawValue.Dword(0));

        var signature = HandshakeValidator.Sign(nonce, "apply", [change]);

        // 模拟写入文件再解析。
        var json = change.ToJson();
        var parsed = ElevatedChange.FromJson(
            JsonDocument.Parse(json).RootElement);

        Assert.NotNull(parsed);
        Assert.True(HandshakeValidator.VerifySignature(nonce, "apply", [parsed!], signature));
    }

    [Fact]
    public void 回滚请求携带原始值时签名覆盖该值()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var revertChange = new ElevatedChange(
            "DeepSystem.LimitDiagnosticData",
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection",
            "AllowTelemetry",
            RegistryHive.LocalMachine,
            RawValue.Dword(3));

        var signature = HandshakeValidator.Sign(nonce, "revert", [revertChange]);

        // 攻击者试图把回滚目标改成另一个值。
        var tampered = revertChange with { Value = RawValue.Dword(0) };

        Assert.False(HandshakeValidator.VerifySignature(nonce, "revert", [tampered], signature));
        Assert.True(HandshakeValidator.VerifySignature(nonce, "revert", [revertChange], signature));
    }
}
