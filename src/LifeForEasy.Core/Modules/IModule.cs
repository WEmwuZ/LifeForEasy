namespace LifeForEasy.Core.Modules;

/// <summary>
/// 内置功能模块。模块是否默认启用作为产品策略写死在代码里，
/// 用户可在设置页覆盖。
/// </summary>
public interface IModule
{
    /// <summary>模块标识，稳定不变。</summary>
    string Id { get; }

    /// <summary>本地化显示名资源键。</summary>
    string DisplayNameKey { get; }

    /// <summary>是否默认启用。可选功能（显卡引导、科技资讯、软件导航）为 false。</summary>
    bool EnabledByDefault { get; }

    /// <summary>导航排序，数值小的靠前。</summary>
    int SortOrder { get; }

    /// <summary>是否为可选功能（默认关闭，需要用户主动开启）。</summary>
    bool IsExtension => !EnabledByDefault;
}
