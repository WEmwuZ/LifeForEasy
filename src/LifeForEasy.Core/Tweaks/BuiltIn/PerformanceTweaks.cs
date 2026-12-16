using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Tweaks.BuiltIn;

/// <summary>
/// 性能与交互相关配置项。全部 HKCU，安全区。
/// </summary>
public static class PerformanceTweaks
{
    private const string ExplorerAdvancedPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private const string DesktopPath = @"Control Panel\Desktop";

    private const string Docs = "https://support.microsoft.com/windows/";

    /// <summary>关闭窗口动画（TaskbarAnimations = 0）。</summary>
    public static TweakDefinition DisableTaskbarAnimations() => new()
    {
        Id = "Performance.DisableTaskbarAnimations",
        DisplayNameKey = "Tweak.DisableTaskbarAnimations.Name",
        SummaryKey = "Tweak.DisableTaskbarAnimations.Summary",
        CategoryId = TweakCategories.Performance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, 
            ExplorerAdvancedPath, "TaskbarAnimations", RawValue.Dword(0), "关闭"),
    };

    /// <summary>显示缩略图预览（IconsOnly = 0）。</summary>
    public static TweakDefinition EnableThumbnails() => new()
    {
        Id = "Performance.EnableThumbnails",
        DisplayNameKey = "Tweak.EnableThumbnails.Name",
        SummaryKey = "Tweak.EnableThumbnails.Summary",
        CategoryId = TweakCategories.Performance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, ExplorerAdvancedPath, "IconsOnly", RawValue.Dword(0), "显示缩略图"),
    };

    /// <summary>菜单显示延迟（MenuShowDelay，REG_SZ，单位毫秒）。设为 100 更跟手。</summary>
    public static TweakDefinition FasterMenuDelay() => new()
    {
        Id = "Performance.FasterMenuDelay",
        DisplayNameKey = "Tweak.FasterMenuDelay.Name",
        SummaryKey = "Tweak.FasterMenuDelay.Summary",
        CategoryId = TweakCategories.Performance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(
            RegistryHive.CurrentUser,
            DesktopPath,
            "MenuShowDelay",
            RawValue.FromString("100"),
            "100 毫秒"),
    };

    /// <summary>注册全部性能配置项。</summary>
    public static TweakCatalog AddAll(TweakCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Register(DisableTaskbarAnimations());
        catalog.Register(EnableThumbnails());
        catalog.Register(FasterMenuDelay());
        return catalog;
    }
}
