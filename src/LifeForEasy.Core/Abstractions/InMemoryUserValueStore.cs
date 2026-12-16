namespace LifeForEasy.Core.Abstractions;

/// <summary>
/// 内存实现，用于单元测试与本地演练，不触碰真实注册表。
/// 同时区分 HKCU 与 HKLM，便于测试跨根键的深度项。
/// </summary>
public sealed class InMemoryUserValueStore : IUserValueStore
{
    private readonly Dictionary<string, RawValue> _values = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(RegistryHive hive, string path, string name)
        => $"{(hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU")}\\{path}\\{name}";

    public string? GetString(string relativePath, string name)
        => GetRaw(relativePath, name).AsString();

    public int? GetInt(string relativePath, string name)
        => GetRaw(relativePath, name).AsInt();

    public bool? GetBool(string relativePath, string name)
        => GetRaw(relativePath, name).AsInt() is { } i ? i != 0 : null;

    public void SetString(string relativePath, string name, string value)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, RawValue.FromString(value));

    public void SetInt(string relativePath, string name, int value)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, RawValue.Dword(value));

    public void SetBool(string relativePath, string name, bool value)
        => SetInt(relativePath, name, value ? 1 : 0);

    public void Delete(string relativePath, string name)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, RawValue.Missing);

    public RawValue GetRaw(string relativePath, string name)
        => GetRaw(RegistryHive.CurrentUser, relativePath, name);

    public void SetRaw(string relativePath, string name, RawValue value)
        => SetRaw(RegistryHive.CurrentUser, relativePath, name, value);

    public RawValue GetRaw(RegistryHive hive, string relativePath, string name)
        => _values.TryGetValue(Key(hive, relativePath, name), out var value) ? value : RawValue.Missing;

    public void SetRaw(RegistryHive hive, string relativePath, string name, RawValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var key = Key(hive, relativePath, name);

        if (value.Kind == RawValueKind.Missing)
        {
            _values.Remove(key);
            return;
        }

        _values[key] = value;
    }

    /// <summary>列出当前全部键值，便于测试断言。</summary>
    public IReadOnlyDictionary<string, RawValue> Dump() => _values;

    /// <summary>便捷方法：向 HKLM 写值，供深度项测试使用。</summary>
    public void SetMachineInt(string relativePath, string name, int value)
        => SetRaw(RegistryHive.LocalMachine, relativePath, name, RawValue.Dword(value));

    /// <summary>便捷方法：读取 HKLM 值。</summary>
    public int? GetMachineInt(string relativePath, string name)
        => GetRaw(RegistryHive.LocalMachine, relativePath, name).AsInt();
}