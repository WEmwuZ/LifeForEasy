namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 硬件探测抽象。真实实现走 DXGI + WMI，测试实现返回固定数据。
/// </summary>
public interface IHardwareDetector
{
    /// <summary>执行一次探测。实现必须具备超时保护，不得阻塞 UI 线程。</summary>
    HardwareSnapshot Detect();
}