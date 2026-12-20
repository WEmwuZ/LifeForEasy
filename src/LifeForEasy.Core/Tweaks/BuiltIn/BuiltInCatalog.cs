namespace LifeForEasy.Core.Tweaks.BuiltIn;

/// <summary>
/// 内置配置项汇总。新增配置项时在此登记。
/// </summary>
public static class BuiltInCatalog
{
    /// <summary>构造包含全部内置配置项的目录。</summary>
    public static TweakCatalog Create()
    {
        var catalog = new TweakCatalog();
        ExplorerTweaks.AddAll(catalog);
        SystemMenuTweak.AddAll(catalog);
        PerformanceTweaks.AddAll(catalog);
        PrivacyTweaks.AddAll(catalog);
        StorageTweaks.AddAll(catalog);
        DeepSystemTweaks.AddAll(catalog);
        return catalog;
    }
}