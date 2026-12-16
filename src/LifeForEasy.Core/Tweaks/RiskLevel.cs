namespace LifeForEasy.Core.Tweaks;

/// <summary>
/// 配置项风险等级。深度项默认不勾选，且需要管理员权限。
/// </summary>
public enum RiskLevel
{
    /// <summary>安全区：用户级、完全可逆、走受支持 API。</summary>
    Safe = 0,

    /// <summary>进阶区：影响范围略大，仍可逆，需向用户说明后果。</summary>
    Advanced = 1,

    /// <summary>深度区：系统级变更，需要管理员权限，默认全关。</summary>
    Deep = 2,
}