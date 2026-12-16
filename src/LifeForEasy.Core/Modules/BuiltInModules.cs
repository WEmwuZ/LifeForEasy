namespace LifeForEasy.Core.Modules;

/// <summary>内置模块定义。顺序即导航顺序。</summary>
public static class BuiltInModules
{
    public const string Hardware = "hardware";
    public const string Optimize = "optimize";
    public const string GpuGuides = "gpu-guides";
    public const string News = "news";
    public const string Catalog = "catalog";
    public const string Themes = "themes";
    public const string Settings = "settings";

    /// <summary>全部内置模块。</summary>
    public static readonly IReadOnlyList<IModule> All =
    [
        // 初始化不再作为独立模块：改为首次启动时主动弹出的弹窗，
        // 用户可在弹窗右上角一键跳过。日常重复使用的能力放在「优化功能」。
        new ModuleDefinition(Hardware, "Module.Hardware", true, 10),
        new ModuleDefinition(Optimize, "Module.Optimize", true, 20),

        // 以下三项属可选功能，默认关闭，需用户在设置中主动启用。
        new ModuleDefinition(GpuGuides, "Module.GpuGuides", false, 30),
        new ModuleDefinition(News, "Module.News", false, 40),
        new ModuleDefinition(Catalog, "Module.Catalog", false, 50),
        new ModuleDefinition(Themes, "Module.Themes", true, 60),
        new ModuleDefinition(Settings, "Module.Settings", true, 90),
    ];

    /// <summary>构造一个已注册全部内置模块的注册表。</summary>
    public static ModuleRegistry CreateRegistry()
    {
        var registry = new ModuleRegistry();
        foreach (var module in All)
        {
            registry.Register(module);
        }

        return registry;
    }

    private sealed record ModuleDefinition(
        string Id,
        string DisplayNameKey,
        bool EnabledByDefault,
        int SortOrder) : IModule;
}
