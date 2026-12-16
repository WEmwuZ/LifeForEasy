using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.Core.Setup;

/// <summary>一个待勾选的配置项，含检测到的当前状态。</summary>
public sealed record SetupOption(
    TweakDefinition Definition,
    TweakState State,
    bool IsSelectedByDefault);

/// <summary>一个步骤及其下的配置项。</summary>
public sealed record SetupStepGroup(
    SetupStep Step,
    IReadOnlyList<SetupOption> Options);

/// <summary>
/// 向导生成的完整计划。UI 只负责展示与勾选，业务判断都在这里。
/// </summary>
public sealed class SetupPlan
{
    private readonly Dictionary<string, bool> _selection = new(StringComparer.Ordinal);

    public SetupPlan(IReadOnlyList<SetupStepGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        Groups = groups;

        foreach (var option in groups.SelectMany(g => g.Options))
        {
            _selection[option.Definition.Id] = option.IsSelectedByDefault;
        }
    }

    /// <summary>按步骤分组的全部可选项。</summary>
    public IReadOnlyList<SetupStepGroup> Groups { get; }

    /// <summary>全部可选项的扁平列表。</summary>
    public IReadOnlyList<SetupOption> AllOptions
        => Groups.SelectMany(g => g.Options).ToList();

    /// <summary>当前已勾选的配置项 Id。</summary>
    public IReadOnlyList<string> SelectedIds
        => _selection.Where(kv => kv.Value).Select(kv => kv.Key).ToList();

    /// <summary>已勾选数量。</summary>
    public int SelectedCount => _selection.Count(kv => kv.Value);

    /// <summary>勾选或取消一项。</summary>
    public void SetSelected(string tweakId, bool selected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tweakId);
        if (!_selection.ContainsKey(tweakId))
        {
            throw new KeyNotFoundException($"计划中不存在配置项：{tweakId}");
        }

        _selection[tweakId] = selected;
    }

    /// <summary>某项是否已勾选。</summary>
    public bool IsSelected(string tweakId)
        => _selection.TryGetValue(tweakId, out var v) && v;

    /// <summary>整步全选或全不选。深度步骤不允许一键全选。</summary>
    public void SetStepSelected(string categoryId, bool selected)
    {
        var group = Groups.FirstOrDefault(g =>
            string.Equals(g.Step.CategoryId, categoryId, StringComparison.Ordinal));

        if (group is null)
        {
            return;
        }

        // 深度区必须逐项确认，禁止批量勾选，降低误操作风险。
        if (group.Step.IsAdvanced && selected)
        {
            return;
        }

        foreach (var option in group.Options)
        {
            _selection[option.Definition.Id] = selected;
        }
    }
}