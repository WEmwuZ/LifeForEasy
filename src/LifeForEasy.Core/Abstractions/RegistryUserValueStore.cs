using Microsoft.Win32;

namespace LifeForEasy.Core.Abstractions;

/// <summary>
/// 基于真实注册表的实现，同时支持 HKCU 与 HKLM。
/// HKCU 无需提权；HKLM 需要管理员权限，权限不足时抛出明确异常。
/// </summary>
public sealed class RegistryUserValueStore : IUserValueStore
{
    /// <summary>读取字符串值（HKCU）。</summary>
    public string? GetString(string relativePath, string name)
        => GetRaw(relativePath, name).AsString();

    /// <summary>读取整数值（HKCU）。</summary>
    public int? GetInt(string relativePath, string name)
        => GetRaw(relativePath, name).AsInt();

    /// <summary>读取布尔值（HKCU）。</summary>
    public bool? GetBool(string relativePath, string name)
        => GetRaw(relativePath, name).AsInt() is { } i ? i != 0 : null;

    /// <summary>写入字符串值（HKCU）。</summary>
    public void SetString(string relativePath, string name, string value)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, RawValue.FromString(value));

    /// <summary>写入整数值（HKCU）。</summary>
    public void SetInt(string relativePath, string name, int value)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, RawValue.Dword(value));

    /// <summary>写入布尔值（HKCU）。</summary>
    public void SetBool(string relativePath, string name, bool value)
        => SetInt(relativePath, name, value ? 1 : 0);

    /// <summary>删除值（HKCU）。</summary>
    public void Delete(string relativePath, string name)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, RawValue.Missing);

    /// <summary>读取原始值（HKCU）。</summary>
    public RawValue GetRaw(string relativePath, string name)
        => GetRaw(RegistryHive.CurrentUser, relativePath, name);

    /// <summary>按原始值写回（HKCU）。</summary>
    public void SetRaw(string relativePath, string name, RawValue value)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, value);

    /// <summary>读取指定根键下的原始值。</summary>
    public RawValue GetRaw(RegistryHive hive, string relativePath, string name)
    {
        try
        {
            using var baseKey = OpenBaseKey(hive, writable: false);
            using var key = baseKey.OpenSubKey(relativePath, writable: false);
            if (key is null)
            {
                return RawValue.Missing;
            }

            var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (raw is null)
            {
                return RawValue.Missing;
            }

            return key.GetValueKind(name) switch
            {
                RegistryValueKind.DWord => RawValue.Dword(Convert.ToInt32(raw)),
                RegistryValueKind.String => RawValue.FromString(raw.ToString() ?? string.Empty),
                RegistryValueKind.ExpandString => new RawValue(
                    RawValueKind.ExpandString, raw.ToString() ?? string.Empty, null),
                _ => RawValue.FromString(raw.ToString() ?? string.Empty),
            };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException(
                $"无法读取 {HiveName(hive)}\\{relativePath}\\{name}：权限不足。", ex);
        }
    }

    /// <summary>
    /// 按原始值写回。Missing 表示删除。
    /// 这是精确回滚的关键：原本不存在就恢复成不存在，原本是 0 就恢复成 0。
    /// </summary>
    public void SetRaw(RegistryHive hive, string relativePath, string name, RawValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        try
        {
            using var baseKey = OpenBaseKey(hive, writable: true);

            if (value.Kind == RawValueKind.Missing)
            {
                using var existing = baseKey.OpenSubKey(relativePath, writable: true);
                existing?.DeleteValue(name, throwOnMissingValue: false);
                return;
            }

            using var key = baseKey.CreateSubKey(relativePath, writable: true)
                ?? throw new InvalidOperationException(
                    $"无法创建注册表键：{HiveName(hive)}\\{relativePath}");

            switch (value.Kind)
            {
                case RawValueKind.DWord:
                    key.SetValue(name, value.Number ?? 0, RegistryValueKind.DWord);
                    break;

                case RawValueKind.ExpandString:
                    key.SetValue(name, value.Text ?? string.Empty, RegistryValueKind.ExpandString);
                    break;

                default:
                    key.SetValue(name, value.Text ?? string.Empty, RegistryValueKind.String);
                    break;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException(
                $"无法写入 {HiveName(hive)}\\{relativePath}\\{name}：权限不足，该操作需要管理员权限。", ex);
        }
    }

    private static RegistryKey OpenBaseKey(RegistryHive hive, bool writable)
        => hive == RegistryHive.LocalMachine
            ? Registry.LocalMachine.OpenSubKey(string.Empty, writable)!
            : Registry.CurrentUser.OpenSubKey(string.Empty, writable)!;

    private static string HiveName(RegistryHive hive)
        => hive == RegistryHive.LocalMachine ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
}