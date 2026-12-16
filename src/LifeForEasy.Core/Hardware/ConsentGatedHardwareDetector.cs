namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 带许可门的硬件探测包装器。所有硬件读取（硬件信息页、显卡引导，
/// 以及将来任何新的调用方）都必须经过这里，确保用户不允许读取时
/// 不会触达 WMI / DXGI 等真实探测实现。
///
/// 许可只取决于用户的选择，与管理员权限、深度功能开关均无关。
/// </summary>
public sealed class ConsentGatedHardwareDetector : IHardwareDetector
{
    private readonly IHardwareDetector _inner;
    private readonly Func<bool> _isAllowed;

    public ConsentGatedHardwareDetector(IHardwareDetector inner, Func<bool> isAllowed)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(isAllowed);

        _inner = inner;
        _isAllowed = isAllowed;
    }

    /// <summary>当前是否允许读取硬件信息。</summary>
    public bool IsAllowed => _isAllowed();

    /// <summary>执行探测。未获允许时直接返回空快照，不调用底层探测器。</summary>
    public HardwareSnapshot Detect()
        => _isAllowed() ? _inner.Detect() : HardwareSnapshot.Empty;
}
