using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Tweaks.BuiltIn;

/// <summary>
/// 深度区配置项。全部位于 HKLM，需要管理员权限，默认全不勾选。
///
/// 选型原则（重要）：
///   只挑"可逆、纯注册表、不影响系统启动与安全组件"的项。
///   明确排除：Defender、UAC、Windows Update、防火墙、启动项、
///   服务启动类型、驱动相关设置。这些一旦改错会难以恢复，
///   也是商店审核明确关注的范围。
/// </summary>
public static class DeepSystemTweaks
{
    private const string TelemetryPath =
        @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";

    private const string SearchPath =
        @"SOFTWARE\Policies\Microsoft\Windows\Windows Search";

    private const string Docs =
        "https://learn.microsoft.com/windows/client-management/mdm/";

    /// <summary>
    /// 限制诊断数据级别为"仅必需"（HKLM 策略项）。
    /// 对应微软官方文档 AllowTelemetry，取值 0/1 均可逆。
    /// </summary>
    public static TweakDefinition LimitDiagnosticData() => new()
    {
        Id = "DeepSystem.LimitDiagnosticData",
        DisplayNameKey = "Tweak.LimitDiagnosticData.Name",
        SummaryKey = "Tweak.LimitDiagnosticData.Summary",
        CategoryId = TweakCategories.DeepSystem,
        Risk = RiskLevel.Deep,
        Scope = TweakScope.AllUsers,
        DocsUrl = "https://learn.microsoft.com/windows/privacy/configure-windows-diagnostic-data-in-your-organization",
        Binding = new ValueBinding(
            RegistryHive.LocalMachine, TelemetryPath, "AllowTelemetry", RawValue.Dword(1), "仅必需"),
    };

    /// <summary>
    /// 关闭搜索框中的网络搜索结果（HKLM 策略项）。
    /// 对应微软官方文档 ConnectedSearchUseWeb。
    /// </summary>
    public static TweakDefinition DisableWebSearchInStart() => new()
    {
        Id = "DeepSystem.DisableWebSearchInStart",
        DisplayNameKey = "Tweak.DisableWebSearchInStart.Name",
        SummaryKey = "Tweak.DisableWebSearchInStart.Summary",
        CategoryId = TweakCategories.DeepSystem,
        Risk = RiskLevel.Deep,
        Scope = TweakScope.AllUsers,
        DocsUrl = "https://learn.microsoft.com/windows/client-management/mdm/policy-csp-search",
        Binding = new ValueBinding(
            RegistryHive.LocalMachine, SearchPath, "ConnectedSearchUseWeb", RawValue.Dword(0), "关闭"),
    };

    /// <summary>注册全部深度项。</summary>
    public static TweakCatalog AddAll(TweakCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Register(LimitDiagnosticData());
        catalog.Register(DisableWebSearchInStart());
        return catalog;
    }
}
