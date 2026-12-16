namespace LifeForEasy.Core.Tweaks;

/// <summary>
/// 配置项目录。负责注册、查找与按分类分组，并做依赖与冲突校验。
/// </summary>
public sealed class TweakCatalog
{
    private readonly Dictionary<string, TweakDefinition> _byId = new(StringComparer.Ordinal);

    /// <summary>注册一个配置项。Id 必须唯一。</summary>
    public TweakCatalog Register(TweakDefinition tweak)
    {
        ArgumentNullException.ThrowIfNull(tweak);
        ArgumentException.ThrowIfNullOrWhiteSpace(tweak.Id);

        if (!_byId.TryAdd(tweak.Id, tweak))
        {
            throw new InvalidOperationException($"配置项 Id 重复：{tweak.Id}");
        }

        return this;
    }

    /// <summary>全部配置项，按分类与风险排序。</summary>
    public IReadOnlyList<TweakDefinition> All
        => _byId.Values
            .OrderBy(t => t.CategoryId, StringComparer.Ordinal)
            .ThenBy(t => t.Risk)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToList();

    /// <summary>按 Id 获取，不存在返回 null。</summary>
    public TweakDefinition? Find(string id)
        => _byId.TryGetValue(id, out var t) ? t : null;

    /// <summary>按分类获取。</summary>
    public IReadOnlyList<TweakDefinition> ByCategory(string categoryId)
        => All.Where(t => string.Equals(t.CategoryId, categoryId, StringComparison.Ordinal)).ToList();

    /// <summary>列出全部分类 Id，保持稳定顺序。</summary>
    public IReadOnlyList<string> Categories
        => All.Select(t => t.CategoryId).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// 预检：校验依赖完整性、循环依赖、冲突项。
    /// 返回的错误信息会直接显示给用户。
    /// </summary>
    public PreflightReport Preflight(IEnumerable<string> selectedIds)
    {
        ArgumentNullException.ThrowIfNull(selectedIds);
        var selected = new HashSet<string>(selectedIds, StringComparer.Ordinal);
        var errors = new List<string>();

        foreach (var id in selected)
        {
            if (!_byId.TryGetValue(id, out var tweak))
            {
                errors.Add($"未知的配置项：{id}");
                continue;
            }

            foreach (var dep in tweak.DependsOn)
            {
                if (!selected.Contains(dep))
                {
                    errors.Add($"「{tweak.Id}」依赖「{dep}」，请一并勾选。");
                }
            }

            foreach (var conflict in tweak.ConflictsWith)
            {
                if (selected.Contains(conflict))
                {
                    errors.Add($"「{tweak.Id}」与「{conflict}」冲突，不能同时启用。");
                }
            }
        }

        if (HasCycle(selected))
        {
            errors.Add("检测到循环依赖，请调整选择。");
        }

        return new PreflightReport(errors.Count == 0, errors);
    }

    /// <summary>
    /// 按依赖做拓扑排序，返回实际执行顺序。依赖项排在被依赖项之后。
    /// </summary>
    public IReadOnlyList<TweakDefinition> ResolveExecutionOrder(IEnumerable<string> selectedIds)
    {
        ArgumentNullException.ThrowIfNull(selectedIds);
        var selected = new HashSet<string>(selectedIds, StringComparer.Ordinal);
        var ordered = new List<TweakDefinition>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);

        void Visit(string id)
        {
            if (!visited.Add(id))
            {
                return;
            }

            if (!_byId.TryGetValue(id, out var tweak))
            {
                return;
            }

            if (visiting.Add(id))
            {
                foreach (var dep in tweak.DependsOn)
                {
                    Visit(dep);
                }

                visiting.Remove(id);
            }

            ordered.Add(tweak);
        }

        foreach (var id in selected)
        {
            Visit(id);
        }

        return ordered;
    }

    private bool HasCycle(IReadOnlySet<string> selected)
    {
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var done = new HashSet<string>(StringComparer.Ordinal);

        bool Walk(string id)
        {
            if (done.Contains(id))
            {
                return false;
            }

            if (!visiting.Add(id))
            {
                return true;
            }

            if (_byId.TryGetValue(id, out var tweak))
            {
                foreach (var dep in tweak.DependsOn)
                {
                    if (selected.Contains(dep) && Walk(dep))
                    {
                        return true;
                    }
                }
            }

            visiting.Remove(id);
            done.Add(id);
            return false;
        }

        return selected.Any(Walk);
    }
}

/// <summary>预检结果。</summary>
public sealed record PreflightReport(bool IsValid, IReadOnlyList<string> Errors);