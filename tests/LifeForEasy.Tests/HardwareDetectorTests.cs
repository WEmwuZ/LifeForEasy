using LifeForEasy.Core.Hardware;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>显卡厂商判定测试，覆盖三家厂商与兜底路径。</summary>
public sealed class HardwareDetectorTests
{
    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_2484", GpuVendor.Nvidia)]
    [InlineData(@"PCI\VEN_1002&DEV_73FF", GpuVendor.Amd)]
    [InlineData(@"PCI\VEN_8086&DEV_46A6", GpuVendor.Intel)]
    [InlineData(@"PCI\VEN_1414&DEV_008C", GpuVendor.Microsoft)]
    [InlineData(@"PCI\VEN_1234&DEV_0001", GpuVendor.Unknown)]
    [InlineData(null, GpuVendor.Unknown)]
    public void 应按PNP设备ID判定厂商(string? pnp, GpuVendor expected)
    {
        Assert.Equal(expected, GpuVendorDetector.FromPnpDeviceId(pnp));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", GpuVendor.Nvidia)]
    [InlineData("AMD Radeon RX 7800 XT", GpuVendor.Amd)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", GpuVendor.Intel)]
    [InlineData("Intel(R) UHD Graphics 630", GpuVendor.Intel)]
    [InlineData("Microsoft Basic Display Adapter", GpuVendor.Microsoft)]
    [InlineData("Some Unknown Adapter", GpuVendor.Unknown)]
    public void 应按适配器名称判定厂商(string name, GpuVendor expected)
    {
        Assert.Equal(expected, GpuVendorDetector.FromAdapterName(name));
    }

    [Fact]
    public void PNP判定优先于名称()
    {
        // 名称写成 AMD，但 PNP 是 NVIDIA，应以 PNP 为准。
        var vendor = GpuVendorDetector.Detect(@"PCI\VEN_10DE&DEV_2484", "AMD Radeon");
        Assert.Equal(GpuVendor.Nvidia, vendor);
    }

    [Fact]
    public void 双显卡机型应识别两个厂商()
    {
        var snapshot = new HardwareSnapshot(
            "Windows 11",
            "22631",
            "Intel Core i7",
            16,
            32L * 1024 * 1024 * 1024,
            [
                new GpuInfo("Intel(R) UHD Graphics", GpuVendor.Intel, IsIntegrated: true),
                new GpuInfo("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia),
            ],
            DateTimeOffset.UtcNow);

        Assert.True(snapshot.HasDualGpu);
        Assert.Equal(GpuVendor.Nvidia, snapshot.PrimaryGpu!.Vendor);
        Assert.Equal(2, snapshot.DetectedVendors.Count);
    }
}