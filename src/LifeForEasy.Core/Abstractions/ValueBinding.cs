using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.Core.Abstractions;

/// <summary>
/// 一个注册表值的声明式绑定：位置 + 目标值 + 展示文本。
///
/// 这是修复"回滚破坏用户设置"的核心设计。配置项不再手写回滚逻辑，
/// 而是声明"要把哪个值改成什么"，框架负责：
///   1. 应用前读取原始值存入快照；
///   2. 回滚时把原始值原样写回。
///
/// 应用与回滚统一通过 <see cref="IUserValueStore"/> 的 SetRaw/GetRaw 完成，
/// 存储实现内部同时支持 HKCU 与 HKLM（见 RegistryUserValueStore）。
/// </summary>
public sealed record ValueBinding(
    RegistryHive Hive,
    string RelativePath,
    string Name,
    RawValue Target,
    string TargetDisplayText)
{
    /// <summary>读取当前值供展示。</summary>
    public RawValue Read(IUserValueStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return store.GetRaw(Hive, RelativePath, Name);
    }

    /// <summary>把目标值写入。</summary>
    public void Apply(IUserValueStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        store.SetRaw(Hive, RelativePath, Name, Target);
    }

    /// <summary>把原始值写回。</summary>
    public void Restore(IUserValueStore store, RawValue prior)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(prior);
        store.SetRaw(Hive, RelativePath, Name, prior);
    }

    /// <summary>判断当前是否已是目标值。</summary>
    public bool IsSatisfiedBy(RawValue current)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (current.Kind == RawValueKind.Missing)
        {
            return Target.Kind == RawValueKind.Missing;
        }

        if (current.Kind != Target.Kind)
        {
            return false;
        }

        return Target.Kind == RawValueKind.DWord
            ? current.Number == Target.Number
            : string.Equals(current.Text, Target.Text, StringComparison.Ordinal);
    }
}