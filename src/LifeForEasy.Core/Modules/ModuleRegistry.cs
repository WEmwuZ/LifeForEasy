namespace LifeForEasy.Core.Modules;

/// <summary>
/// 模块注册表。负责枚举内置模块并维护用户的启用状态覆盖。
/// </summary>
public sealed class ModuleRegistry
{
    private readonly List<IModule> _modules = [];

    /// <summary>注册一个模块。</summary>
    public ModuleRegistry Register(IModule module)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (_modules.Any(m => m.Id == module.Id))
        {
            throw new InvalidOperationException($"模块 Id 重复：{module.Id}");
        }

        _modules.Add(module);
        return this;
    }

    /// <summary>按排序返回全部模块。</summary>
    public IReadOnlyList<IModule> All
        => _modules.OrderBy(m => m.SortOrder).ToList();

    /// <summary>计算模块在当前用户配置下是否启用。</summary>
    /// <param name="moduleId">模块标识。</param>
    /// <param name="overrides">用户在设置页做的覆盖（模块 Id → 是否启用）。</param>
    public bool IsEnabled(string moduleId, IReadOnlyDictionary<string, bool> overrides)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(overrides);

        var module = _modules.FirstOrDefault(m => m.Id == moduleId)
            ?? throw new KeyNotFoundException($"未注册的模块：{moduleId}");

        return overrides.TryGetValue(moduleId, out var value) ? value : module.EnabledByDefault;
    }

    /// <summary>返回当前启用且应出现在导航中的模块。</summary>
    public IReadOnlyList<IModule> VisibleModules(IReadOnlyDictionary<string, bool> overrides)
        => All.Where(m => IsEnabled(m.Id, overrides)).ToList();
}