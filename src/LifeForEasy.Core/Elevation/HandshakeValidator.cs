using System.Security.Cryptography;
using System.Text;
using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Elevation;

/// <summary>
/// 提权握手机制。
///
/// 设计目标：即使攻击者能启动 Elevated.exe，也无法让它执行任意注册表写入。
/// 四重校验：
///   1. nonce 由主程序生成，一次性使用，防重放；
///   2. 请求体带 HMAC 签名，密钥编译期固定，防篡改；
///   3. 请求中的每个 TweakId 必须落在编译期白名单内；
///   4. 每项的注册表路径必须与白名单登记的一致（见 ElevatedWhitelist 校验）。
/// </summary>
public static class HandshakeValidator
{
    /// <summary>
    /// 共享密钥。这是"防误用/防篡改"的对称校验，不是密钥保管方案。
    /// 提权侧本身以管理员运行，真正的防线是白名单 + 路径一致性 + 不执行外部代码。
    /// </summary>
    private static readonly byte[] SharedKey =
    [
        0x4C, 0x46, 0x45, 0x2D, 0x45, 0x6C, 0x65, 0x76,
        0x61, 0x74, 0x65, 0x2D, 0x56, 0x32, 0x2D, 0x4B,
    ];

    /// <summary>生成一次性 nonce。</summary>
    public static string CreateNonce() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// 计算请求签名。参与签名的内容覆盖每项的路径、名称、根键与值类型，
    /// 因此任何一项被篡改都会导致校验失败。
    /// </summary>
    public static string Sign(
        string nonce,
        string operation,
        IEnumerable<ElevatedChange> changes,
        string? snapshotDatabasePath = null,
        string? snapshotRevertTweakId = null,
        Guid? snapshotId = null,
        string? snapshotReason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(changes);

        var payload = new StringBuilder();
        payload.Append(nonce).Append('|').Append(operation);

        foreach (var change in changes.OrderBy(c => c.TweakId, StringComparer.Ordinal))
        {
            payload.Append('|')
                   .Append(change.TweakId).Append(':')
                   .Append(change.Hive == RegistryHive.LocalMachine ? "hklm" : "hkcu").Append(':')
                   .Append(change.RelativePath).Append(':')
                   .Append(change.Name).Append(':')
                   .Append(change.Value.Kind).Append(':')
                   .Append(change.Value.Number?.ToString() ?? "-").Append(':')
                   .Append(change.Value.Text ?? "-").Append(':')
                   .Append(change.PriorValue?.Kind.ToString() ?? "-").Append(':')
                   .Append(change.PriorValue?.Number?.ToString() ?? "-").Append(':')
                   .Append(change.PriorValue?.Text ?? "-");
        }

        // 快照归属字段同样纳入签名：防止提权助手把快照写到未授权的路径或改标其它项。
        if (!string.IsNullOrEmpty(snapshotDatabasePath)
            || !string.IsNullOrEmpty(snapshotRevertTweakId)
            || snapshotId is not null
            || !string.IsNullOrEmpty(snapshotReason))
        {
            payload.Append("|snap:").Append(snapshotDatabasePath ?? "-");
            payload.Append("|revert:").Append(snapshotRevertTweakId ?? "-");
            payload.Append("|sid:").Append(snapshotId?.ToString("N") ?? "-");
            payload.Append("|reason:").Append(snapshotReason ?? "-");
        }

        var bytes = Encoding.UTF8.GetBytes(payload.ToString());
        var hash = HMACSHA256.HashData(SharedKey, bytes);
        return Convert.ToHexString(hash);
    }

    /// <summary>校验签名。固定时间比较，避免时序侧信道。</summary>
    public static bool VerifySignature(
        string nonce,
        string operation,
        IEnumerable<ElevatedChange> changes,
        string signature,
        string? snapshotDatabasePath = null,
        string? snapshotRevertTweakId = null,
        Guid? snapshotId = null,
        string? snapshotReason = null)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        var expected = Sign(
            nonce, operation, changes, snapshotDatabasePath, snapshotRevertTweakId, snapshotId, snapshotReason);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(signature);

        return expectedBytes.Length == actualBytes.Length
               && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
