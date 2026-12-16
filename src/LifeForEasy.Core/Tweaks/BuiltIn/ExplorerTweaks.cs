using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Tweaks.BuiltIn;

/// <summary>
/// 资源管理器配置项。全部位于 HKCU，属安全区，无需提权。
/// 采用声明式绑定：回滚由框架按原始值还原，不会把用户原有设置改坏。
/// </summary>
public static class ExplorerTweaks
{
    private const string AdvancedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private const string Docs = "https://support.microsoft.com/windows/";

    /// <summary>显示文件扩展名（HideFileExt = 0）。</summary>
    public static TweakDefinition ShowFileExtensions() => new()
    {
        Id = "Explorer.ShowFileExtensions",
        DisplayNameKey = "Tweak.ShowFileExtensions.Name",
        SummaryKey = "Tweak.ShowFileExtensions.Summary",
        CategoryId = TweakCategories.Appearance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, AdvancedPath, "HideFileExt", RawValue.Dword(0), "显示"),
    };

    /// <summary>显示隐藏文件（Hidden = 1）。</summary>
    public static TweakDefinition ShowHiddenFiles() => new()
    {
        Id = "Explorer.ShowHiddenFiles",
        DisplayNameKey = "Tweak.ShowHiddenFiles.Name",
        SummaryKey = "Tweak.ShowHiddenFiles.Summary",
        CategoryId = TweakCategories.Appearance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, AdvancedPath, "Hidden", RawValue.Dword(1), "显示"),
    };

    /// <summary>打开资源管理器时显示"此电脑"（LaunchTo = 1）。</summary>
    public static TweakDefinition OpenToThisPc() => new()
    {
        Id = "Explorer.OpenToThisPc",
        DisplayNameKey = "Tweak.OpenToThisPc.Name",
        SummaryKey = "Tweak.OpenToThisPc.Summary",
        CategoryId = TweakCategories.Appearance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, AdvancedPath, "LaunchTo", RawValue.Dword(1), "此电脑"),
    };

    /// <summary>标题栏显示完整路径（CabinetState\FullPath = 1，对应文件夹选项同名开关）。</summary>
    public static TweakDefinition ShowFullPathInTitle() => new()
    {
        Id = "Explorer.ShowFullPathInTitle",
        DisplayNameKey = "Tweak.ShowFullPathInTitle.Name",
        SummaryKey = "Tweak.ShowFullPathInTitle.Summary",
        CategoryId = TweakCategories.Appearance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CabinetState",
            "FullPath",
            RawValue.Dword(1),
            "显示完整路径"),
    };

    /// <summary>注册全部资源管理器配置项。</summary>
    public static TweakCatalog AddAll(TweakCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Register(ShowFileExtensions());
        catalog.Register(ShowHiddenFiles());
        catalog.Register(OpenToThisPc());
        catalog.Register(ShowFullPathInTitle());
        return catalog;
    }
}
