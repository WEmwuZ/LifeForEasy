namespace LifeForEasy.Core.Hardware;

/// <summary>显卡厂商。</summary>
public enum GpuVendor
{
    Unknown = 0,
    Nvidia = 1,
    Amd = 2,
    Intel = 3,

    /// <summary>微软基础显示适配器 / 远程桌面虚拟适配器，无厂商引导意义。</summary>
    Microsoft = 4,
}