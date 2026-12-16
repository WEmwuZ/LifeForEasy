namespace LifeForEasy.Core.Abstractions;

/// <summary>
/// 注册表值读写抽象，同时覆盖 HKCU 与 HKLM。
///
/// 为什么两种根键共用一个接口：应用与回滚必须走同一套读写路径，
/// 否则深度项（HKLM）的回滚逻辑会和用户级项分叉，容易漏掉。
/// 权限差异由实现内部处理，写 HKLM 失败时抛明确异常。
///
/// 除强类型便捷方法外还提供原始值读写：回滚必须能精确还原用户原有设置，
/// 只靠强类型方法无法区分"原本不存在"与"原本是 0"。
/// </summary>
public interface IUserValueStore
{
    /// <summary>读取字符串值，不存在时返回 null（默认 HKCU）。</summary>
    string? GetString(string relativePath, string name);

    /// <summary>读取整数值，不存在或类型不符时返回 null（默认 HKCU）。</summary>
    int? GetInt(string relativePath, string name);

    /// <summary>读取布尔值（默认 HKCU）。</summary>
    bool? GetBool(string relativePath, string name);

    /// <summary>写入字符串值（默认 HKCU）。</summary>
    void SetString(string relativePath, string name, string value);

    /// <summary>写入整数值（默认 HKCU）。</summary>
    void SetInt(string relativePath, string name, int value);

    /// <summary>写入布尔值（默认 HKCU）。</summary>
    void SetBool(string relativePath, string name, bool value);

    /// <summary>删除值（默认 HKCU）。</summary>
    void Delete(string relativePath, string name);

    /// <summary>读取原始值，保留类型信息（默认 HKCU）。</summary>
    RawValue GetRaw(string relativePath, string name);

    /// <summary>按原始值写回（默认 HKCU）。</summary>
    void SetRaw(string relativePath, string name, RawValue value);

    /// <summary>读取指定根键下的原始值。</summary>
    RawValue GetRaw(RegistryHive hive, string relativePath, string name);

    /// <summary>向指定根键按原始值写回。</summary>
    void SetRaw(RegistryHive hive, string relativePath, string name, RawValue value);
}