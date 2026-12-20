using LifeForEasy.Core.Abstractions;

namespace LifeForEasy.Core.Tweaks;

/// <summary>
/// 单个配置项定义。Id 是稳定契约：发布后永不复用，因为它同时是
/// 快照、回滚与用户配方的关联键。
///
/// 两种实现方式：
///   1. 声明式：设置 <see cref="Binding"/>，框架负责检测、应用、精确回滚；
///   2. 委托式：设置 Detect/Apply/Revert，用于无法用单个注册表值表达的项。
/// 声明式优先，因为它天然支持按原始值回滚。
/// </summary>
public sealed class TweakDefinition
{
    /// <summary>稳定标识，例如 "Explorer.ShowFileExtensions"。</summary>
    public required string Id { get; init; }

    /// <summary>本地化显示名资源键。</summary>
    public required string DisplayNameKey { get; init; }

    /// <summary>所属分类，对应向导中的一个步骤。</summary>
    public required string CategoryId { get; init; }

    /// <summary>风险等级。</summary>
    public required RiskLevel Risk { get; init; }

    /// <summary>作用域。</summary>
    public required TweakScope Scope { get; init; }

    /// <summary>一句话说明。</summary>
    public string SummaryKey { get; init; } = string.Empty;

    /// <summary>官方文档链接，作为"受支持方法"的审查证据。</summary>
    public string? DocsUrl { get; init; }

    /// <summary>依赖项 Id。</summary>
    public IReadOnlyList<string> DependsOn { get; init; } = [];

    /// <summary>冲突项 Id。</summary>
    public IReadOnlyList<string> ConflictsWith { get; init; } = [];

    /// <summary>
    /// 声明式值绑定。设置后由框架统一处理检测、应用与按原始值回滚，
    /// 不需要再提供 Detect/Apply/Revert。
    /// </summary>
    public ValueBinding? Binding { get; init; }

    /// <summary>
    /// 附加的声明式值绑定。用于一个配置项需要同时写入多个注册表值的场景
    /// （例如完整右键菜单需要写入两个 CLSID 的 InprocServer32 默认值）。
    /// 仅在设置了 <see cref="Binding"/>（主绑定）时有效；全部绑定作为一个整体检测、应用与回滚。
    /// </summary>
    public IReadOnlyList<ValueBinding> AdditionalBindings { get; init; } = [];

    /// <summary>全部声明式绑定：主绑定在前，附加绑定按声明顺序跟随；委托式项为空。</summary>
    public IReadOnlyList<ValueBinding> AllBindings
        => Binding is null ? [] : [Binding, .. AdditionalBindings];

    /// <summary>检测当前状态（委托式）。</summary>
    public Func<ITweakContext, TweakState>? Detect { get; init; }

    /// <summary>应用变更（委托式）。</summary>
    public Func<ITweakContext, TweakResult>? Apply { get; init; }

    /// <summary>
    /// 回滚变更（委托式）。参数为应用前记录的原始值，
    /// 实现应据此还原，而不是写死默认值。
    /// </summary>
    public Func<ITweakContext, RawValue, TweakResult>? Revert { get; init; }

    /// <summary>是否需要管理员权限。</summary>
    public bool RequiresElevation => Risk == RiskLevel.Deep || Scope == TweakScope.AllUsers;

    /// <summary>是否可执行。</summary>
    public bool IsActionable
        => AllBindings.Count > 0
           || (Detect is not null && Apply is not null && Revert is not null);

    /// <summary>是否为声明式配置项。</summary>
    public bool IsDeclarative => Binding is not null;
}
