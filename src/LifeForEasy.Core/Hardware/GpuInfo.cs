namespace LifeForEasy.Core.Hardware;

/// <summary>单个显示适配器的信息。</summary>
public sealed record GpuInfo(
    string Name,
    GpuVendor Vendor,
    string? PnpDeviceId = null,
    string? DriverVersion = null,
    string? DriverDate = null,
    bool IsIntegrated = false,
    long? AdapterRamBytes = null,
    long? DedicatedVideoMemoryBytes = null,
    string? MemorySource = null)
{
    /// <summary>是否有可展示的厂商引导内容。</summary>
    public bool HasVendorGuide => Vendor is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel;
}
