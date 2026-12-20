namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 一次硬件探测的结果。全部为本地读取，不上传任何数据。
/// </summary>
public sealed record HardwareSnapshot(
    string OsDescription,
    string OsBuild,
    string CpuName,
    int LogicalProcessorCount,
    long TotalPhysicalMemoryBytes,
    IReadOnlyList<GpuInfo> Gpus,
    DateTimeOffset CapturedAt,
    MainboardInfo? Mainboard = null,
    MemoryInfo? Memory = null,
    WindowsVersionInfo? WindowsVersion = null,
    string? BootMode = null,
    SecurityInfo? Security = null,
    IReadOnlyList<MonitorInfo>? Monitors = null)
{
    /// <summary>
    /// 空快照。用户不允许读取硬件信息时，门控探测器返回它，
    /// 调用方拿不到任何真实的 CPU、内存与显卡数据。
    /// </summary>
    public static HardwareSnapshot Empty { get; } = new(
        string.Empty,
        string.Empty,
        string.Empty,
        0,
        0,
        [],
        default,
        null,
        null,
        null,
        null,
        null,
        null);

    /// <summary>是否为双显卡机型（核显 + 独显）。</summary>
    public bool HasDualGpu
        => Gpus.Count(g => g.HasVendorGuide) >= 2;

    /// <summary>优先返回独立显卡，其次任意可识别显卡。</summary>
    public GpuInfo? PrimaryGpu
        => Gpus.FirstOrDefault(g => !g.IsIntegrated && g.HasVendorGuide)
           ?? Gpus.FirstOrDefault(g => g.HasVendorGuide);

    /// <summary>本次探测识别到的厂商集合，用于决定显卡引导页显示哪些内容。</summary>
    public IReadOnlyList<GpuVendor> DetectedVendors
        => Gpus.Select(g => g.Vendor)
               .Where(v => v is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel)
               .Distinct()
               .ToList();
}
