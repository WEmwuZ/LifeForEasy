using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Tweaks.BuiltIn;

/// <summary>
/// 完整右键菜单磁贴：声明式系统设置项，不发送任何快捷键。
/// 向当前用户注册表写入两个 CLSID 的 InprocServer32 (默认) 值（空字符串），
/// 启用 Windows 经典完整右键菜单：任意位置右键直接展开全部选项，无需再点「显示更多选项」。
///
/// 两条值作为一个整体检测、应用与回滚：全部写入才算已应用；回滚时按快照记录的两个原始值
/// 精确还原（原本不存在就删除，原本有值就写回原值）。
/// </summary>
public static class SystemMenuTweak
{
    /// <summary>配置项稳定 Id。</summary>
    public const string Id = "System.ShortcutMenu";

    /// <summary>名称资源键。</summary>
    public const string DisplayNameResourceKey = "Tweak.SystemMenu.Name";

    /// <summary>说明资源键。</summary>
    public const string SummaryResourceKey = "Tweak.SystemMenu.Summary";

    /// <summary>第一个 CLSID 的 InprocServer32 相对路径（Windows 11 经典菜单启用项）。</summary>
    public const string PrimaryPath =
        @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";

    /// <summary>第二个 CLSID 的 InprocServer32 相对路径（较新版本 Windows 11 需要的补充启用项）。</summary>
    public const string SecondaryPath =
        @"Software\Classes\CLSID\{51668040-5e31-4023-bbe3-149163bd80f1}\InprocServer32";

    /// <summary>注册表 (默认) 值名称。</summary>
    public const string DefaultValueName = "";

    /// <summary>构造完整右键菜单磁贴定义。</summary>
    public static TweakDefinition Create() => new()
    {
        Id = Id,
        DisplayNameKey = DisplayNameResourceKey,
        SummaryKey = SummaryResourceKey,
        CategoryId = TweakCategories.Appearance,
        Risk = RiskLevel.Safe,
        Scope = TweakScope.CurrentUser,
        DocsUrl = "https://support.microsoft.com/windows/",
        Binding = new ValueBinding(
            RegistryHive.CurrentUser,
            PrimaryPath,
            DefaultValueName,
            RawValue.FromString(string.Empty),
            "启用"),
        AdditionalBindings =
        [
            new ValueBinding(
                RegistryHive.CurrentUser,
                SecondaryPath,
                DefaultValueName,
                RawValue.FromString(string.Empty),
                "启用"),
        ],
    };

    /// <summary>注册完整右键菜单磁贴。</summary>
    public static TweakCatalog AddAll(TweakCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        catalog.Register(Create());
        return catalog;
    }
}
