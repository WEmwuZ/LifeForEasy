namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 从 PNP 设备 ID 与适配器名称判定显卡厂商。纯函数，便于单元测试，
/// 判定顺序为：PNP ID 优先（可靠），名称兜底。
/// </summary>
public static class GpuVendorDetector
{
    private const string NvidiaVen = "VEN_10DE";
    private const string AmdVen = "VEN_1002";
    private const string IntelVen = "VEN_8086";
    private const string MicrosoftVen = "VEN_1414";

    /// <summary>从 PNP 设备 ID 判定厂商，无法判定返回 Unknown。</summary>
    public static GpuVendor FromPnpDeviceId(string? pnpDeviceId)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
        {
            return GpuVendor.Unknown;
        }

        var upper = pnpDeviceId.ToUpperInvariant();

        if (upper.Contains(NvidiaVen, StringComparison.Ordinal))
        {
            return GpuVendor.Nvidia;
        }

        if (upper.Contains(AmdVen, StringComparison.Ordinal))
        {
            return GpuVendor.Amd;
        }

        if (upper.Contains(IntelVen, StringComparison.Ordinal))
        {
            return GpuVendor.Intel;
        }

        if (upper.Contains(MicrosoftVen, StringComparison.Ordinal))
        {
            return GpuVendor.Microsoft;
        }

        return GpuVendor.Unknown;
    }

    /// <summary>从适配器名称判定厂商，用于缺少 PNP ID 时的兜底。</summary>
    public static GpuVendor FromAdapterName(string? adapterName)
    {
        if (string.IsNullOrWhiteSpace(adapterName))
        {
            return GpuVendor.Unknown;
        }

        var name = adapterName.ToUpperInvariant();

        if (name.Contains("NVIDIA", StringComparison.Ordinal)
            || name.Contains("GEFORCE", StringComparison.Ordinal)
            || name.Contains("QUADRO", StringComparison.Ordinal)
            || name.Contains("TITAN", StringComparison.Ordinal))
        {
            return GpuVendor.Nvidia;
        }

        if (name.Contains("AMD", StringComparison.Ordinal)
            || name.Contains("RADEON", StringComparison.Ordinal)
            || name.Contains("ATI ", StringComparison.Ordinal))
        {
            return GpuVendor.Amd;
        }

        if (name.Contains("INTEL", StringComparison.Ordinal)
            || name.Contains("ARC", StringComparison.Ordinal)
            || name.Contains("IRIS", StringComparison.Ordinal)
            || name.Contains("UHD GRAPHICS", StringComparison.Ordinal)
            || name.Contains("HD GRAPHICS", StringComparison.Ordinal))
        {
            return GpuVendor.Intel;
        }

        if (name.Contains("MICROSOFT BASIC DISPLAY", StringComparison.Ordinal)
            || name.Contains("REMOTE DISPLAY", StringComparison.Ordinal)
            || name.Contains("BASIC RENDER DRIVER", StringComparison.Ordinal))
        {
            return GpuVendor.Microsoft;
        }

        return GpuVendor.Unknown;
    }

    /// <summary>组合判定：PNP ID 优先，名称兜底。</summary>
    public static GpuVendor Detect(string? pnpDeviceId, string? adapterName)
    {
        var byPnp = FromPnpDeviceId(pnpDeviceId);
        return byPnp != GpuVendor.Unknown ? byPnp : FromAdapterName(adapterName);
    }
}