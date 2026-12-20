using LifeForEasy.Core.Guides;
using LifeForEasy.Core.Hardware;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 显卡引导「建议操作」与开发者显卡模拟（A0.020-fix2）纯规则测试：
///   - 常规模式建议只包含“未安装”的驱动 / 厂商软件（已安装的与旧形态软件不进入建议）；
///   - 开发者模拟模式展示所选厂商全部软件建议；
///   - 三种厂商模拟数据均为：一个厂商显卡且驱动正常、全部厂商软件未安装。
/// </summary>
public sealed class GpuGuideAdviceTests
{
    private static GpuAdapterDiagnosis Adapter(GpuVendor vendor, GpuDriverStatus status)
        => new(
            "模拟显卡",
            vendor,
            null,
            null,
            null,
            status,
            null,
            null,
            "reason",
            false,
            false,
            GpuProbeSource.Wmi,
            null,
            []);

    private static GpuComponentCheck Component(
        GpuSoftwareKind kind,
        GpuVendor vendor,
        GpuComponentState state,
        bool optional = false,
        bool legacy = false)
        => new(
            kind,
            vendor,
            GpuComponentRole.ManagementApp,
            "软件-" + kind,
            state,
            null,
            null,
            [],
            [],
            "https://example.com/official/" + kind,
            "https://example.com/secondary/" + kind,
            optional,
            legacy);

    private static GpuGuideDiagnosis Diagnosis(
        GpuVendor vendor,
        IReadOnlyList<GpuAdapterDiagnosis>? adapters = null,
        IReadOnlyList<GpuComponentCheck>? components = null,
        IReadOnlyList<GpuNotice>? notices = null)
        => new(
            adapters ?? [Adapter(vendor, GpuDriverStatus.Healthy)],
            components ?? [],
            notices ?? [],
            [vendor],
            true,
            GpuDetectionConfidence.High,
            null,
            DateTimeOffset.Now);

    [Fact]
    public void 空诊断或未评估诊断不生成建议()
    {
        Assert.Empty(GpuGuideAdvicePlanner.Build(null));
        Assert.Empty(GpuGuideAdvicePlanner.Build(GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now)));
    }

    [Fact]
    public void 常规模式只展示未安装且非旧形态的软件()
    {
        var diagnosis = Diagnosis(
            GpuVendor.Nvidia,
            components:
            [
                Component(GpuSoftwareKind.NvidiaApp, GpuVendor.Nvidia, GpuComponentState.Present),
                Component(GpuSoftwareKind.NvidiaControlPanel, GpuVendor.Nvidia, GpuComponentState.Missing),
                Component(GpuSoftwareKind.NvidiaGeForceExperience, GpuVendor.Nvidia, GpuComponentState.Missing, legacy: true),
            ]);

        var advice = GpuGuideAdvicePlanner.Build(diagnosis);

        var only = Assert.Single(advice);
        Assert.Equal(GpuAdviceKind.Software, only.Kind);
        Assert.Equal(GpuSoftwareKind.NvidiaControlPanel, only.SoftwareKind);
        Assert.Equal("安装 软件-NvidiaControlPanel", only.Title);
        Assert.Equal("https://example.com/official/NvidiaControlPanel", only.OfficialUrl);
        Assert.Equal("https://example.com/secondary/NvidiaControlPanel", only.SecondaryUrl);
        Assert.DoesNotContain(advice, a => a.SoftwareKind == GpuSoftwareKind.NvidiaApp);
        Assert.DoesNotContain(advice, a => a.SoftwareKind == GpuSoftwareKind.NvidiaGeForceExperience);
    }

    [Fact]
    public void 开发者模拟模式展示该厂商全部软件组件()
    {
        var diagnosis = Diagnosis(
            GpuVendor.Nvidia,
            components:
            [
                Component(GpuSoftwareKind.NvidiaApp, GpuVendor.Nvidia, GpuComponentState.Present),
                Component(GpuSoftwareKind.NvidiaControlPanel, GpuVendor.Nvidia, GpuComponentState.Missing),
                Component(GpuSoftwareKind.NvidiaGeForceExperience, GpuVendor.Nvidia, GpuComponentState.Missing, legacy: true),
            ]);

        var advice = GpuGuideAdvicePlanner.Build(diagnosis, showAll: true);

        Assert.Equal(3, advice.Count);
        Assert.Contains(advice, a => a.SoftwareKind == GpuSoftwareKind.NvidiaApp);
        Assert.Contains(advice, a => a.SoftwareKind == GpuSoftwareKind.NvidiaControlPanel);
        Assert.Contains(advice, a => a.SoftwareKind == GpuSoftwareKind.NvidiaGeForceExperience && a.IsLegacy);
        Assert.Contains("开发者调试模式", advice[0].Detail);
    }

    [Fact]
    public void 驱动未安装时生成官方下载建议且驱动正常时不生成()
    {
        var notice = new GpuNotice(
            GpuNoticeKind.DriverMissing,
            GpuNoticeSeverity.Critical,
            GpuVendor.Nvidia,
            null,
            "NVIDIA 显卡驱动未安装",
            "检测到 NVIDIA 显卡，但未安装显卡驱动。",
            GpuSoftwareRuleTable.NvidiaDriverUrl,
            GpuSoftwareRuleTable.NvidiaAppUrl);

        var missing = Diagnosis(
            GpuVendor.Nvidia,
            adapters: [Adapter(GpuVendor.Nvidia, GpuDriverStatus.Missing)],
            notices: [notice]);

        var advice = Assert.Single(GpuGuideAdvicePlanner.Build(missing));
        Assert.Equal(GpuAdviceKind.Driver, advice.Kind);
        Assert.Equal("安装 NVIDIA 显卡驱动", advice.Title);
        Assert.Equal(notice.Detail, advice.Detail);
        Assert.Equal(GpuSoftwareRuleTable.NvidiaDriverUrl, advice.OfficialUrl);
        Assert.Equal(GpuSoftwareRuleTable.NvidiaAppUrl, advice.SecondaryUrl);

        var healthy = Diagnosis(GpuVendor.Nvidia);
        Assert.Empty(GpuGuideAdvicePlanner.Build(healthy));
    }

    [Fact]
    public void 可选软件未安装也应进入建议并带可选说明()
    {
        var diagnosis = Diagnosis(
            GpuVendor.Intel,
            components:
            [
                Component(GpuSoftwareKind.IntelDriverSupportAssistant, GpuVendor.Intel, GpuComponentState.Missing, optional: true),
            ]);

        var advice = Assert.Single(GpuGuideAdvicePlanner.Build(diagnosis));
        Assert.Equal(GpuSoftwareKind.IntelDriverSupportAssistant, advice.SoftwareKind);
        Assert.True(advice.IsOptional);
        Assert.Contains("可选组件", advice.Detail);
    }

    // ── 开发者显卡模拟 ────────────────────────────────────

    [Fact]
    public void 模拟选项顺序与展示名保留原话()
    {
        Assert.Equal(
            [GpuVendorSimulation.Local, GpuVendorSimulation.Nvidia, GpuVendorSimulation.Intel, GpuVendorSimulation.Amd],
            GpuGuideSimulation.All.ToArray());
        Assert.Equal(["本机", "Nvidia", "Intel", "AMD"],
            GpuGuideSimulation.All.Select(GpuGuideSimulation.DisplayName).ToArray());
        Assert.Equal(GpuVendorSimulation.Local, GpuGuideSimulation.Normalize((GpuVendorSimulation)99));
        Assert.Null(GpuGuideSimulation.SimulatedVendor(GpuVendorSimulation.Local));
        Assert.Equal(GpuVendor.Nvidia, GpuGuideSimulation.SimulatedVendor(GpuVendorSimulation.Nvidia));
        Assert.Equal(GpuVendor.Intel, GpuGuideSimulation.SimulatedVendor(GpuVendorSimulation.Intel));
        Assert.Equal(GpuVendor.Amd, GpuGuideSimulation.SimulatedVendor(GpuVendorSimulation.Amd));
    }

    [Theory]
    [InlineData(GpuVendorSimulation.Nvidia, GpuVendor.Nvidia, 3, 2)]
    [InlineData(GpuVendorSimulation.Intel, GpuVendor.Intel, 4, 3)]
    [InlineData(GpuVendorSimulation.Amd, GpuVendor.Amd, 2, 1)]
    public void 模拟诊断应为所选厂商显卡驱动正常且软件全部未安装(
        GpuVendorSimulation option, GpuVendor expectedVendor, int allSoftwareCount, int normalSuggestionCount)
    {
        var (snapshot, diagnosis) = GpuGuideSimulation.Build(option);

        var gpu = Assert.Single(snapshot.Gpus);
        Assert.Equal(expectedVendor, gpu.Vendor);
        Assert.Equal([expectedVendor], snapshot.DetectedVendors);
        Assert.False(snapshot.HasDualGpu);

        Assert.True(diagnosis.IsEvaluated);
        Assert.Equal([expectedVendor], diagnosis.RelevantVendors);
        var adapter = Assert.Single(diagnosis.Adapters);
        Assert.Equal(expectedVendor, adapter.Vendor);
        Assert.Equal(GpuDriverStatus.Healthy, adapter.Status);

        Assert.Equal(allSoftwareCount, diagnosis.Components.Count);
        Assert.All(diagnosis.Components, c =>
        {
            Assert.Equal(expectedVendor, c.Vendor);
            Assert.Equal(GpuComponentState.Missing, c.State);
        });

        var normal = GpuGuideAdvicePlanner.Build(diagnosis);
        Assert.Equal(normalSuggestionCount, normal.Count);
        Assert.All(normal, a => Assert.False(a.IsLegacy));

        var all = GpuGuideAdvicePlanner.Build(diagnosis, showAll: true);
        Assert.Equal(allSoftwareCount, all.Count);
        Assert.All(all, a => Assert.Equal(GpuAdviceKind.Software, a.Kind));
    }

    [Fact]
    public void 本机选项不构造模拟数据()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GpuGuideSimulation.Build(GpuVendorSimulation.Local));
    }
}
