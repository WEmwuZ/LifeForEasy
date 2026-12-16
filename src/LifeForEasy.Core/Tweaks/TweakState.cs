namespace LifeForEasy.Core.Tweaks;

/// <summary>配置项当前状态的类别。</summary>
public enum TweakStateKind
{
    /// <summary>无法确定，通常是检测失败或系统不支持。</summary>
    Unknown = 0,

    /// <summary>尚未应用，与系统默认值一致。</summary>
    NotApplied = 1,

    /// <summary>已应用。</summary>
    Applied = 2,

    /// <summary>当前系统上不适用，例如缺少对应硬件或系统版本过低。</summary>
    NotApplicable = 3,
}

/// <summary>
/// 配置项状态。同时携带"当前值"和"目标值"的展示文本，
/// 供汇总页显示"当前值 → 目标值"。
/// </summary>
public sealed record TweakState(
    TweakStateKind Kind,
    string? CurrentValueText = null,
    string? TargetValueText = null,
    string? Reason = null)
{
    public static TweakState Unknown(string? reason = null) => new(TweakStateKind.Unknown, Reason: reason);

    public static TweakState NotApplied(string? current = null, string? target = null)
        => new(TweakStateKind.NotApplied, current, target);

    public static TweakState Applied(string? current = null, string? target = null)
        => new(TweakStateKind.Applied, current, target);

    public static TweakState NotApplicable(string reason)
        => new(TweakStateKind.NotApplicable, Reason: reason);

    public bool IsApplied => Kind == TweakStateKind.Applied;

    public bool IsSelectable => Kind is TweakStateKind.NotApplied or TweakStateKind.Applied;
}