using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Tweaks.BuiltIn;

/// <summary>
/// 存储与维护相关配置项。全部 HKCU，安全区。
/// </summary>
public static class StorageTweaks
{
    private const string ExplorerPolicyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

    private const string ExplorerAdvancedPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private const string Docs = "https://support.microsoft.com/windows/storage";

    /// <summary>删除文件前确认（Policies\Explorer\ConfirmFileDelete = 1，对应回收站属性同名开关）。</summary>
    public static TweakDefinition ConfirmBeforeDelete() => new()
    {
        Id = "Storage.ConfirmBeforeDelete",
        DisplayNameKey = "Tweak.ConfirmBeforeDelete.Name",
        SummaryKey = "Tweak.ConfirmBeforeDelete.Summary",
        CategoryId = TweakCategories.Storage,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(
            RegistryHive.CurrentUser,
            ExplorerPolicyPath,
            "ConfirmFileDelete",
            RawValue.Dword(1),
            "显示确认"),
    };

    /// <summary>显示状态栏（Explorer\Advanced\ShowStatusBar = 1，文件夹选项 View 中的同名开关）。</summary>
    public static TweakDefinition ShowStatusBar() => new()
    {
        Id = "Storage.ShowStatusBar",
        DisplayNameKey = "Tweak.ShowStatusBar.Name",
        SummaryKey = "Tweak.ShowStatusBar.Summary",
        CategoryId = TweakCategories.Storage,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(
            RegistryHive.CurrentUser,
            ExplorerAdvancedPath,
            "ShowStatusBar",
            RawValue.Dword(1),
            "显示"),
    };

    /// <summary>注册全部存储配置项。</summary>
    public static TweakCatalog AddAll(TweakCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Register(ConfirmBeforeDelete());
        catalog.Register(ShowStatusBar());
        return catalog;
    }
}
