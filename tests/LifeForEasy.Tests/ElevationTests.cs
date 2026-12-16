using LifeForEasy.Core.Abstractions;
using LifeForEasy.Core.Elevation;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>提权握手、白名单与路径一致性测试。</summary>
public sealed class ElevationTests
{
    private static ElevatedChange MakeChange(
        string id,
        string path = @"SOFTWARE\Test",
        string name = "Value",
        int number = 1)
        => new(id, path, name, RegistryHive.LocalMachine, RawValue.Dword(number));

    [Fact]
    public void 正确签名应通过校验()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var changes = new[] { MakeChange("A"), MakeChange("B") };
        var signature = HandshakeValidator.Sign(nonce, "apply", changes);

        Assert.True(HandshakeValidator.VerifySignature(nonce, "apply", changes, signature));
    }

    [Fact]
    public void 篡改配置项Id应导致校验失败()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var signature = HandshakeValidator.Sign(nonce, "apply", [MakeChange("A")]);

        Assert.False(HandshakeValidator.VerifySignature(
            nonce, "apply", [MakeChange("A"), MakeChange("B")], signature));
    }

    [Fact]
    public void 篡改注册表路径应导致校验失败()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var signature = HandshakeValidator.Sign(nonce, "apply", [MakeChange("A")]);

        // 同一 Id 但换了路径，签名必须不匹配。
        Assert.False(HandshakeValidator.VerifySignature(
            nonce, "apply", [MakeChange("A", path: @"SOFTWARE\Evil")], signature));
    }

    [Fact]
    public void 篡改值内容应导致校验失败()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var signature = HandshakeValidator.Sign(nonce, "apply", [MakeChange("A", number: 1)]);

        Assert.False(HandshakeValidator.VerifySignature(
            nonce, "apply", [MakeChange("A", number: 2)], signature));
    }

    [Fact]
    public void 篡改根键应导致校验失败()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var signature = HandshakeValidator.Sign(nonce, "apply", [MakeChange("A")]);

        var tampered = new[]
        {
            MakeChange("A") with { Hive = RegistryHive.CurrentUser },
        };

        Assert.False(HandshakeValidator.VerifySignature(nonce, "apply", tampered, signature));
    }

    [Fact]
    public void 篡改操作类型应导致校验失败()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var signature = HandshakeValidator.Sign(nonce, "apply", [MakeChange("A")]);

        Assert.False(HandshakeValidator.VerifySignature(nonce, "revert", [MakeChange("A")], signature));
    }

    [Fact]
    public void 签名与Id顺序无关()
    {
        var nonce = HandshakeValidator.CreateNonce();
        var changes = new[] { MakeChange("B"), MakeChange("A") };
        var signature = HandshakeValidator.Sign(nonce, "apply", changes);

        Assert.True(HandshakeValidator.VerifySignature(
            nonce, "apply", [MakeChange("A"), MakeChange("B")], signature));
    }

    [Fact]
    public void 空签名应被拒绝()
    {
        var nonce = HandshakeValidator.CreateNonce();
        Assert.False(HandshakeValidator.VerifySignature(
            nonce, "apply", [MakeChange("A")], string.Empty));
    }

    [Fact]
    public void 每次生成的nonce应不同()
    {
        Assert.NotEqual(HandshakeValidator.CreateNonce(), HandshakeValidator.CreateNonce());
    }

    [Fact]
    public void 白名单不应包含安全区配置项()
    {
        Assert.False(ElevatedWhitelist.Contains("Explorer.ShowFileExtensions"));
        Assert.False(ElevatedWhitelist.Contains("Privacy.DisableSuggestedContent"));
    }

    [Fact]
    public void 白名单应包含深度配置项()
    {
        Assert.True(ElevatedWhitelist.Count > 0);
        Assert.True(ElevatedWhitelist.Contains("DeepSystem.LimitDiagnosticData"));
    }

    [Fact]
    public void 白名单应全部为HKLM()
    {
        // 提权只用于机器级写入，出现 HKCU 说明配置项定级错了。
        foreach (var id in ElevatedWhitelist.Ids)
        {
            Assert.Equal(RegistryHive.LocalMachine, ElevatedWhitelist.Find(id)!.Hive);
        }
    }

    [Fact]
    public void 路径一致时校验通过()
    {
        var entry = ElevatedWhitelist.Find("DeepSystem.LimitDiagnosticData")!;

        Assert.True(ElevatedWhitelist.Matches(
            entry.TweakId, entry.Hive, entry.RelativePath, entry.Name));
    }

    [Fact]
    public void 路径被替换时校验应失败()
    {
        var entry = ElevatedWhitelist.Find("DeepSystem.LimitDiagnosticData")!;

        // 合法 Id 但伪造路径，必须拒绝。
        Assert.False(ElevatedWhitelist.Matches(
            entry.TweakId, entry.Hive, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", entry.Name));
    }

    [Fact]
    public void 名称被替换时校验应失败()
    {
        var entry = ElevatedWhitelist.Find("DeepSystem.LimitDiagnosticData")!;

        Assert.False(ElevatedWhitelist.Matches(
            entry.TweakId, entry.Hive, entry.RelativePath, "SomeOtherValue"));
    }

    [Fact]
    public void 根键不符时校验应失败()
    {
        var entry = ElevatedWhitelist.Find("DeepSystem.LimitDiagnosticData")!;

        Assert.False(ElevatedWhitelist.Matches(
            entry.TweakId, RegistryHive.CurrentUser, entry.RelativePath, entry.Name));
    }

    [Fact]
    public void 未知Id应不在白名单内()
    {
        Assert.False(ElevatedWhitelist.Contains("Not.Exist"));
        Assert.False(ElevatedWhitelist.Contains(string.Empty));
    }

    [Fact]
    public void 变更项应能往返JSON()
    {
        var original = MakeChange("A", @"SOFTWARE\Test", "Value", 7);
        var restored = ElevatedChange.FromJson(
            System.Text.Json.JsonDocument.Parse(original.ToJson()).RootElement);

        Assert.NotNull(restored);
        Assert.Equal("A", restored!.TweakId);
        Assert.Equal(@"SOFTWARE\Test", restored.RelativePath);
        Assert.Equal(7, restored.Value.Number);
        Assert.Equal(RegistryHive.LocalMachine, restored.Hive);
    }
}
