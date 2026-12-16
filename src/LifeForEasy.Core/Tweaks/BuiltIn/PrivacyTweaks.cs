using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Tweaks.BuiltIn;

/// <summary>
/// 隐私与通知相关配置项。全部 HKCU，安全区。
/// </summary>
public static class PrivacyTweaks
{
    private const string ContentDeliveryPath =
        @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    private const string ExplorerAdvancedPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private const string Docs =
        "https://support.microsoft.com/windows/privacy";

    /// <summary>关闭"建议内容"（SubscribedContent-338389Enabled = 0）。</summary>
    public static TweakDefinition DisableSuggestedContent() => new()
    {
        Id = "Privacy.DisableSuggestedContent",
        DisplayNameKey = "Tweak.DisableSuggestedContent.Name",
        SummaryKey = "Tweak.DisableSuggestedContent.Summary",
        CategoryId = TweakCategories.Privacy,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, 
            ContentDeliveryPath, "SubscribedContent-338389Enabled", RawValue.Dword(0), "关闭"),
    };

    /// <summary>关闭 Windows 提示与技巧（SoftLandingEnabled = 0）。</summary>
    public static TweakDefinition DisableSoftLanding() => new()
    {
        Id = "Privacy.DisableSoftLanding",
        DisplayNameKey = "Tweak.DisableSoftLanding.Name",
        SummaryKey = "Tweak.DisableSoftLanding.Summary",
        CategoryId = TweakCategories.Privacy,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, 
            ContentDeliveryPath, "SoftLandingEnabled", RawValue.Dword(0), "关闭"),
    };

    /// <summary>关闭同步提供程序通知（ShowSyncProviderNotifications = 0）。</summary>
    public static TweakDefinition DisableSyncProviderNotification() => new()
    {
        Id = "Privacy.DisableSyncProviderNotification",
        DisplayNameKey = "Tweak.DisableSyncProviderNotification.Name",
        SummaryKey = "Tweak.DisableSyncProviderNotification.Summary",
        CategoryId = TweakCategories.Privacy,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = Docs,
        Binding = new ValueBinding(RegistryHive.CurrentUser, 
            ExplorerAdvancedPath, "ShowSyncProviderNotifications", RawValue.Dword(0), "关闭"),
    };

    /// <summary>注册全部隐私配置项。</summary>
    public static TweakCatalog AddAll(TweakCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Register(DisableSuggestedContent());
        catalog.Register(DisableSoftLanding());
        catalog.Register(DisableSyncProviderNotification());
        return catalog;
    }
}
