using LifeForEasy.Core.Hardware;

namespace LifeForEasy.Core.Guides;

/// <summary>开发者模式下的显卡模拟读取选项（下拉顺序：本机、Nvidia、Intel、AMD）。</summary>
public enum GpuVendorSimulation
{
    /// <summary>本机真实检测（不模拟）。</summary>
    Local = 0,

    /// <summary>模拟读取 NVIDIA 显卡。</summary>
    Nvidia = 1,

    /// <summary>模拟读取 Intel 显卡。</summary>
    Intel = 2,

    /// <summary>模拟读取 AMD 显卡。</summary>
    Amd = 3,
}

/// <summary>
/// 显卡引导的开发者模拟数据构造（A0.020-fix2）。仅由纯数据与纯规则组成：
/// 不调用 WMI / DXGI / 注册表 / 文件系统，也不修改任何系统设置。
/// 构造一个指定厂商的健康显卡适配器（无任何厂商软件安装证据），经
/// <see cref="GpuGuideDiagnoser.Diagnose"/> 得到该厂商的驱动正常、软件全部未安装的诊断；
/// 因此“建议操作”在该厂商下会展示全部软件建议。
/// </summary>
public static class GpuGuideSimulation
{
    /// <summary>下拉列表选项（展示顺序）。</summary>
    public static IReadOnlyList<GpuVendorSimulation> All { get; } =
        [GpuVendorSimulation.Local, GpuVendorSimulation.Nvidia, GpuVendorSimulation.Intel, GpuVendorSimulation.Amd];

    /// <summary>选项展示名。</summary>
    public static string DisplayName(GpuVendorSimulation option) => Normalize(option) switch
    {
        GpuVendorSimulation.Nvidia => "Nvidia",
        GpuVendorSimulation.Intel => "Intel",
        GpuVendorSimulation.Amd => "AMD",
        _ => "本机",
    };

    /// <summary>把未定义的值归一到本机。</summary>
    public static GpuVendorSimulation Normalize(GpuVendorSimulation option)
        => Enum.IsDefined(typeof(GpuVendorSimulation), option) ? option : GpuVendorSimulation.Local;

    /// <summary>把模拟选项映射为显卡厂商；本机返回 null。</summary>
    public static GpuVendor? SimulatedVendor(GpuVendorSimulation option) => Normalize(option) switch
    {
        GpuVendorSimulation.Nvidia => GpuVendor.Nvidia,
        GpuVendorSimulation.Intel => GpuVendor.Intel,
        GpuVendorSimulation.Amd => GpuVendor.Amd,
        _ => null,
    };

    /// <summary>构造某个模拟厂商的快照与诊断（本机选项抛出异常，调用方应先判断）。</summary>
    public static (HardwareSnapshot Snapshot, GpuGuideDiagnosis Diagnosis) Build(GpuVendorSimulation option)
    {
        var vendor = SimulatedVendor(option)
            ?? throw new ArgumentOutOfRangeException(nameof(option), option, "本机模式没有模拟数据");

        var (name, pnp, driverVersion, driverDate) = vendor switch
        {
            GpuVendor.Nvidia => (
                "NVIDIA GeForce RTX 4060",
                @"PCI\VEN_10DE&DEV_2882",
                "32.0.15.6070",
                "20241118000000.000000+480"),
            GpuVendor.Amd => (
                "AMD Radeon RX 9070 GRE",
                @"PCI\VEN_1002&DEV_7550",
                "32.0.32029.2010",
                "20261118000000.000000+480"),
            GpuVendor.Intel => (
                "Intel(R) Arc(TM) A770 Graphics",
                @"PCI\VEN_8086&DEV_56A0",
                "32.0.101.7026",
                "20241118000000.000000+480"),
            _ => throw new ArgumentOutOfRangeException(nameof(option), option, "不支持的模拟厂商"),
        };

        var raw = new RawDisplayAdapter(name, pnp, driverVersion, driverDate, 0, "OK", 3, null, "oem-sim.inf");
        var probe = new GpuProbeSnapshot(
            [raw],
            [],
            [],
            GpuProbeOutcome.Success,
            GpuProbeOutcome.Success,
            [],
            [],
            [],
            [],
            [],
            []);
        var diagnosis = GpuGuideDiagnoser.Diagnose(probe, DateOnly.FromDateTime(DateTime.Now));
        var snapshot = new HardwareSnapshot(
            string.Empty,
            string.Empty,
            string.Empty,
            0,
            0,
            [new GpuInfo(name, vendor, pnp, driverVersion, driverDate)],
            DateTimeOffset.Now);

        return (snapshot, diagnosis);
    }
}
