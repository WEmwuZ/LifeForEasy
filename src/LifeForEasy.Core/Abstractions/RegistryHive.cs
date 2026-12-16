namespace LifeForEasy.Core.Abstractions;

/// <summary>注册表根键。决定是否需要提权。</summary>
public enum RegistryHive
{
    /// <summary>当前用户，HKCU，无需提权。</summary>
    CurrentUser = 0,

    /// <summary>本机所有用户，HKLM，需要管理员权限。</summary>
    LocalMachine = 1,
}