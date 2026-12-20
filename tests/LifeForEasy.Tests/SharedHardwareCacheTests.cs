using System.Text.Json;
using LifeForEasy.Core.Hardware;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// A0.016 新增功能：共享硬件缓存（SharedHardwareCache）、探测回调与管理报告还原显卡逻辑测试。
/// 只覆盖确定性纯逻辑与假探测器，不访问真实 WMI/注册表，不启动 UI。
/// </summary>
public sealed class SharedHardwareCacheTests
{
    private sealed class FakeDetector(Func<HardwareSnapshot> detect) : IHardwareDetector
    {
        public int Calls { get; private set; }

        public HardwareSnapshot Detect()
        {
            Calls++;
            return detect();
        }
    }

    private static readonly DateTimeOffset FixedTime = new(2026, 12, 17, 12, 0, 0, TimeSpan.FromHours(8));

    private static GpuInfo MakeGpu(string name = "NVIDIA GeForce RTX 4060", GpuVendor vendor = GpuVendor.Nvidia)
        => new(
            name,
            vendor,
            "PCI\\VEN_10DE&DEV_2882&SUBSYS_000010DE",
            "31.0.15.5222",
            "2024-01-15",
            IsIntegrated: false,
            AdapterRamBytes: null,
            DedicatedVideoMemoryBytes: 8L * 1024 * 1024 * 1024,
            MemorySource: "DXGI IDXGIAdapter1.DedicatedVideoMemory");

    private static HardwareSnapshot MakeSnapshot(
        IReadOnlyList<GpuInfo>? gpus = null,
        DateTimeOffset? capturedAt = null)
        => new(
            "Windows 11",
            "26100",
            "Test CPU",
            16,
            32L * 1024 * 1024 * 1024,
            gpus ?? [MakeGpu()],
            capturedAt ?? FixedTime);

    [Fact]
    public void 空初始化时无快照且没有显卡快照()
    {
        var cache = new SharedHardwareCache();

        Assert.Null(cache.Snapshot);
        Assert.False(cache.HasGpuSnapshot);
        Assert.Null(cache.CapturedAt);
        Assert.Null(cache.Source);
    }

    [Fact]
    public void 写入含显卡的快照后应可读取并标记HasGpuSnapshot()
    {
        var cache = new SharedHardwareCache();
        var snapshot = MakeSnapshot();

        cache.SetSnapshot(snapshot);

        Assert.Same(snapshot, cache.Snapshot);
        Assert.True(cache.HasGpuSnapshot);
        Assert.Equal(FixedTime, cache.CapturedAt);
        Assert.Equal("NVIDIA GeForce RTX 4060", cache.Snapshot!.Gpus[0].Name);
        Assert.Equal(GpuVendor.Nvidia, cache.Snapshot.Gpus[0].Vendor);
    }

    [Fact]
    public void 再次写入应更新为最新快照与时间()
    {
        var cache = new SharedHardwareCache();
        var first = MakeSnapshot(capturedAt: FixedTime);
        var later = FixedTime.AddMinutes(5);
        var second = MakeSnapshot([MakeGpu("AMD Radeon RX 7800 XT", GpuVendor.Amd)], later);

        cache.SetSnapshot(first);
        cache.SetSnapshot(second);

        Assert.Same(second, cache.Snapshot);
        Assert.True(cache.HasGpuSnapshot);
        Assert.Equal(later, cache.CapturedAt);
        Assert.Equal("AMD Radeon RX 7800 XT", cache.Snapshot!.Gpus[0].Name);
        Assert.Equal(GpuVendor.Amd, cache.Snapshot.Gpus[0].Vendor);
    }

    [Fact]
    public void 空快照与空显卡列表不得覆盖已有有效数据()
    {
        var cache = new SharedHardwareCache();
        var valid = MakeSnapshot();
        cache.SetSnapshot(valid);

        cache.SetSnapshot(HardwareSnapshot.Empty);
        cache.SetSnapshot(null);
        cache.SetSnapshot(MakeSnapshot(gpus: []));

        Assert.Same(valid, cache.Snapshot);
        Assert.True(cache.HasGpuSnapshot);
        Assert.Equal(FixedTime, cache.CapturedAt);
    }

    [Fact]
    public void 空初始化写入空快照后仍为空()
    {
        var cache = new SharedHardwareCache();

        cache.SetSnapshot(HardwareSnapshot.Empty);

        Assert.Null(cache.Snapshot);
        Assert.False(cache.HasGpuSnapshot);
        Assert.Null(cache.CapturedAt);
    }

    [Fact]
    public void Clear应清空缓存并允许再次写入()
    {
        var cache = new SharedHardwareCache();
        cache.SetSnapshot(MakeSnapshot());

        cache.Clear();

        Assert.Null(cache.Snapshot);
        Assert.False(cache.HasGpuSnapshot);
        Assert.Null(cache.CapturedAt);
        Assert.Null(cache.Source);

        var again = MakeSnapshot();
        cache.SetSnapshot(again);
        Assert.Same(again, cache.Snapshot);
        Assert.True(cache.HasGpuSnapshot);
    }

    [Fact]
    public void SetSnapshot传入来源时应记录来源()
    {
        var cache = new SharedHardwareCache();

        cache.SetSnapshot(MakeSnapshot(), "管理员权限探测");

        Assert.Equal("管理员权限探测", cache.Source);
    }

    [Fact]
    public void 多线程并发读写不应抛异常且最终结果一致()
    {
        var cache = new SharedHardwareCache();
        var snapshots = Enumerable.Range(0, 64)
            .Select(i => MakeSnapshot([MakeGpu($"GPU-{i}")], FixedTime.AddSeconds(i)))
            .ToList();

        Parallel.For(0, snapshots.Count, i =>
        {
            cache.SetSnapshot(snapshots[i]);
            _ = cache.HasGpuSnapshot;
            _ = cache.Snapshot;
            if (i % 7 == 0)
            {
                cache.Clear();
            }
        });

        cache.Clear();
        var final = snapshots[^1];
        cache.SetSnapshot(final);
        Assert.Same(final, cache.Snapshot);
        Assert.True(cache.HasGpuSnapshot);
    }

    [Fact]
    public void 原有单参数构造保持兼容且探测成功回调共享缓存()
    {
        var detector = new FakeDetector(() => MakeSnapshot());
        var provider = new SnapshotHardwareInfoProvider(detector);

        var report = provider.GetReport();

        Assert.Equal(1, detector.Calls);
        Assert.Contains(report.Groups, g => g.Key == HardwareReport.DisplayKey);
        Assert.Contains("NVIDIA GeForce RTX 4060", report.Find(HardwareReport.DisplayKey)!.Fields.Select(f => f.Value));
    }

    [Fact]
    public void 探测成功且含显卡时应通过回调写入共享缓存()
    {
        var cache = new SharedHardwareCache();
        var snapshot = MakeSnapshot();
        var provider = new SnapshotHardwareInfoProvider(new FakeDetector(() => snapshot), s => cache.SetSnapshot(s));

        provider.GetReport();

        Assert.Same(snapshot, cache.Snapshot);
        Assert.True(cache.HasGpuSnapshot);
    }

    [Fact]
    public void 探测结果无显卡时不回调且不覆盖缓存()
    {
        var cache = new SharedHardwareCache();
        var valid = MakeSnapshot();
        cache.SetSnapshot(valid);
        var empty = MakeSnapshot(gpus: []);
        var callbacks = 0;
        var provider = new SnapshotHardwareInfoProvider(
            new FakeDetector(() => empty),
            _ => { callbacks++; cache.SetSnapshot(_); });

        var report = provider.GetReport();

        Assert.Equal(0, callbacks);
        Assert.Same(valid, cache.Snapshot);
        Assert.NotNull(report);
    }

    [Fact]
    public void 探测异常时不回调并按原行为降级报告()
    {
        var callbacks = 0;
        var provider = new SnapshotHardwareInfoProvider(
            new FakeDetector(() => throw new FileNotFoundException("sensitive")),
            _ => callbacks++);

        var report = provider.GetReport();

        Assert.Equal(0, callbacks);
        Assert.True(report.HasCollectionFailure);
        Assert.Equal(HardwareCollectionStatus.ComponentUnavailable, report.FailureStatus);
    }

    [Fact]
    public void 缓存回调抛异常不应影响报告返回()
    {
        var snapshot = MakeSnapshot();
        var provider = new SnapshotHardwareInfoProvider(
            new FakeDetector(() => snapshot),
            _ => throw new InvalidOperationException("cache failed"));

        var report = provider.GetReport();

        Assert.False(report.HasCollectionFailure);
        Assert.Contains("Test CPU", report.Find(HardwareReport.ProcessorKey)!.Fields.Select(f => f.Value));
    }

    [Fact]
    public void 管理员报告应还原显卡名称驱动与厂商()
    {
        var original = MakeSnapshot(
        [
            MakeGpu("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia),
            new GpuInfo(
                "Intel(R) UHD Graphics",
                GpuVendor.Intel,
                "PCI\\VEN_8086&DEV_46A2",
                "31.0.101.5333",
                "2024-02-01",
                IsIntegrated: true,
                DedicatedVideoMemoryBytes: 128L * 1024 * 1024,
                MemorySource: "驱动注册表 HardwareInformation.qwMemorySize"),
        ]);
        var report = HardwareReport.FromSnapshot(original);

        var restored = HardwareReportSnapshot.FromReport(report, FixedTime);

        Assert.NotNull(restored);
        Assert.Equal(2, restored!.Gpus.Count);
        Assert.Equal("NVIDIA GeForce RTX 4060", restored.Gpus[0].Name);
        Assert.Equal(GpuVendor.Nvidia, restored.Gpus[0].Vendor);
        Assert.Equal("31.0.15.5222", restored.Gpus[0].DriverVersion);
        Assert.Equal("2024-01-15", restored.Gpus[0].DriverDate);
        Assert.False(restored.Gpus[0].IsIntegrated);
        Assert.Equal(8L * 1024 * 1024 * 1024, restored.Gpus[0].DedicatedVideoMemoryBytes);
        Assert.Equal(GpuVendor.Intel, restored.Gpus[1].Vendor);
        Assert.True(restored.Gpus[1].IsIntegrated);
        Assert.Equal(128L * 1024 * 1024, restored.Gpus[1].DedicatedVideoMemoryBytes);
        Assert.Equal(FixedTime, restored.CapturedAt);
    }

    [Fact]
    public void 管理员载荷往返后应能还原可识别厂商的显卡并写入缓存()
    {
        var cache = new SharedHardwareCache();
        var report = HardwareReport.FromSnapshot(MakeSnapshot([MakeGpu("AMD Radeon RX 7800 XT", GpuVendor.Amd)]));
        var json = JsonSerializer.Serialize(HardwareProbePayload.FromReport(report));
        var payload = JsonSerializer.Deserialize<HardwareProbePayload>(json);

        var restored = HardwareReportSnapshot.FromReport(payload!.ToReport(), FixedTime);
        cache.SetSnapshot(restored);

        Assert.True(cache.HasGpuSnapshot);
        Assert.Equal(GpuVendor.Amd, cache.Snapshot!.Gpus.Single().Vendor);
        Assert.Equal("AMD Radeon RX 7800 XT", cache.Snapshot.Gpus.Single().Name);
        Assert.Equal("31.0.15.5222", cache.Snapshot.Gpus.Single().DriverVersion);
    }

    [Fact]
    public void 空报告与无显卡报告还原返回null()
    {
        Assert.Null(HardwareReportSnapshot.FromReport(null, FixedTime));
        Assert.Null(HardwareReportSnapshot.FromReport(HardwareReport.Empty, FixedTime));
        Assert.Null(HardwareReportSnapshot.FromReport(HardwareReport.CreateFailure(HardwareCollectionStatus.QueryFailed), FixedTime));
        Assert.Null(HardwareReportSnapshot.FromReport(HardwareReport.FromSnapshot(MakeSnapshot(gpus: [])), FixedTime));
    }
}
