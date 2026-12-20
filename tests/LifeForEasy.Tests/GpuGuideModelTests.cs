using LifeForEasy.Core.Guides;
using LifeForEasy.Core.Hardware;
using LifeForEasy.Core.Tweaks;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 显卡引导模块的新增功能测试（纯规则/数据，不触碰真实系统、不启动 UI）：
///   - GuideCatalog.ForVendors / ForSnapshot 兼容；
///   - 诊断提供者的许可门控、单飞去抖与异常折叠；
///   - 诊断聚合模型的派生属性与规则表完整性；
///   - 真实内容包加载 0 错误、保留既有 id 与 https 官方 URL。
/// </summary>
public sealed class GpuGuideModelTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    private static GpuAdapterDiagnosis Adapter(string name, GpuVendor vendor, GpuDriverStatus status = GpuDriverStatus.Healthy) =>
        new(name, vendor, null, "32.0.0.1", "2026-11-18", status, 0, "OK", "ok", false, false, GpuProbeSource.Wmi, null, []);

    private static GpuNotice Notice(GpuNoticeKind kind, GpuNoticeSeverity severity, GpuVendor? vendor = null, string? url = null, string? second = null) =>
        new(kind, severity, vendor, null, kind.ToString(), "detail", url, second);

    private static GpuGuideDiagnosis Diagnosis(
        IReadOnlyList<GpuNotice>? notices = null,
        IReadOnlyList<GpuAdapterDiagnosis>? adapters = null,
        IReadOnlyList<GpuComponentCheck>? components = null,
        GpuVendor[]? vendors = null,
        bool evaluated = true,
        GpuDetectionConfidence confidence = GpuDetectionConfidence.High) =>
        new(adapters ?? [], components ?? [], notices ?? [], vendors ?? [], evaluated, confidence, null, DateTimeOffset.Now);

    // ── GuideCatalog.ForVendors ─────────────────────────────

    private static string GuideJson(string vendor, string id = "x.guide") => $$"""
        {
          "vendor": "{{vendor}}",
          "entries": [
            { "id": "{{id}}", "title": "条目", "section": "驱动获取", "body": "正文",
              "officialUrl": "https://example.com/", "verifiedOn": "2026-12-14", "riskLevel": "Safe",
              "contributor": "预置", "isCommunity": false }
          ]
        }
        """;

    [Fact]
    public void ForVendors应按传入顺序返回对应厂商内容()
    {
        var catalog = new GuideCatalog()
            .LoadFromJson(GuideJson("Nvidia", "n"))
            .LoadFromJson(GuideJson("Amd", "a"))
            .LoadFromJson(GuideJson("Intel", "i"));

        var entries = catalog.ForVendors([GpuVendor.Intel, GpuVendor.Nvidia, GpuVendor.Intel]);

        Assert.Equal(["i", "n", "i"], entries.Select(e => e.Id));
    }

    [Fact]
    public void ForVendors空列表返回空且无内容厂商被忽略()
    {
        var catalog = new GuideCatalog().LoadFromJson(GuideJson("Nvidia", "n"));

        Assert.Empty(catalog.ForVendors([]));
        Assert.Empty(catalog.ForVendors([GpuVendor.Amd]));
        Assert.Empty(catalog.ForVendors([GpuVendor.Unknown, GpuVendor.Microsoft]));
    }

    [Fact]
    public void ForSnapshot应委托ForVendors保持行为不变()
    {
        var catalog = new GuideCatalog()
            .LoadFromJson(GuideJson("Nvidia", "n"))
            .LoadFromJson(GuideJson("Intel", "i"));

        var snapshot = new HardwareSnapshot("Windows 11", "26100", "CPU", 8, 16L * 1024 * 1024 * 1024,
            [
                new GpuInfo("Intel UHD Graphics", GpuVendor.Intel, IsIntegrated: true),
                new GpuInfo("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia),
            ], DateTimeOffset.UtcNow);

        var fromSnapshot = catalog.ForSnapshot(snapshot);
        var fromVendors = catalog.ForVendors(snapshot.DetectedVendors);

        Assert.Equal(fromVendors.Select(e => e.Id), fromSnapshot.Select(e => e.Id));
        Assert.Equal(["i", "n"], fromSnapshot.Select(e => e.Id));
    }

    [Fact]
    public void ForSnapshot空快照返回空内容()
    {
        var catalog = new GuideCatalog().LoadFromJson(GuideJson("Nvidia"));

        Assert.Empty(catalog.ForSnapshot(HardwareSnapshot.Empty));
    }

    // ── 诊断提供者许可门控 / 单飞 / 异常折叠 ───────────────

    private sealed class FakeProbe : IGpuProbe
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public Exception? Throw { get; set; }
        public TaskCompletionSource? Gate { get; set; }
        public GpuProbeSnapshot Snapshot { get; set; } = GpuProbeSnapshot.Empty;
        public GpuProbeSnapshot Collect()
        {
            Interlocked.Increment(ref _calls);
            if (Throw is not null)
            {
                throw Throw;
            }

            return Snapshot;
        }
    }

    [Fact]
    public async Task 未许可时提供者不得调用探测器()
    {
        var probe = new FakeProbe();
        var provider = new GpuGuideDiagnosisProvider(probe, () => false, () => Today);

        var diagnosis = await provider.DiagnoseAsync();

        Assert.Equal(0, probe.Calls);
        Assert.False(diagnosis.IsEvaluated);
        Assert.Contains(diagnosis.Notices, n => n.Kind == GpuNoticeKind.LicenseNotGranted);
        Assert.Empty(diagnosis.Adapters);
    }

    [Fact]
    public async Task 已许可时提供者应探测并返回诊断()
    {
        var probe = new FakeProbe
        {
            Snapshot = new GpuProbeSnapshot(
                [new RawDisplayAdapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", "32.0.15.6070", "2026-11-18", 0, "OK", 3, null, null)],
                [], [], GpuProbeOutcome.Success, GpuProbeOutcome.Success, [], [], [], [], [], []),
        };
        var provider = new GpuGuideDiagnosisProvider(probe, () => true, () => Today);

        var diagnosis = await provider.DiagnoseAsync();

        Assert.Equal(1, probe.Calls);
        Assert.True(diagnosis.IsEvaluated);
        Assert.Single(diagnosis.Adapters);
        Assert.Equal(GpuDriverStatus.Healthy, diagnosis.Adapters[0].Status);
        Assert.Equal(GpuVendor.Nvidia, diagnosis.RelevantVendors[0]);
    }

    [Fact]
    public async Task 探测器抛异常时应折叠为未评估诊断不向调用方抛出()
    {
        var probe = new FakeProbe { Throw = new InvalidOperationException("boom") };
        var provider = new GpuGuideDiagnosisProvider(probe, () => true);

        var diagnosis = await provider.DiagnoseAsync();

        Assert.Equal(1, probe.Calls);
        Assert.False(diagnosis.IsEvaluated);
        Assert.DoesNotContain(diagnosis.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
    }

    [Fact]
    public async Task 并发重复调用应复用同一任务单飞不重复探测()
    {
        var probe = new FakeProbe();
        var provider = new GpuGuideDiagnosisProvider(probe, () => true);

        var first = provider.DiagnoseAsync();
        var second = provider.DiagnoseAsync();

        Assert.Same(first, second);
        await Task.WhenAll(first, second);
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task 完成后再次调用应重新探测()
    {
        var probe = new FakeProbe();
        var provider = new GpuGuideDiagnosisProvider(probe, () => true);

        await provider.DiagnoseAsync();
        await provider.DiagnoseAsync();

        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public void 诊断模型派生属性应区分驱动问题软件告警与全部健康()
    {
        var missing = Diagnosis(notices: [Notice(GpuNoticeKind.DriverMissing, GpuNoticeSeverity.Critical, GpuVendor.Nvidia)]);
        Assert.True(missing.HasDriverProblem);
        Assert.False(missing.HasSoftwareWarning);
        Assert.False(missing.IsAllHealthy);

        var software = Diagnosis(notices: [Notice(GpuNoticeKind.SoftwareMissing, GpuNoticeSeverity.Warning, GpuVendor.Amd)]);
        Assert.False(software.HasDriverProblem);
        Assert.True(software.HasSoftwareWarning);
        Assert.False(software.IsAllHealthy);

        var infoOnly = Diagnosis(notices: [Notice(GpuNoticeKind.DetectionIncomplete, GpuNoticeSeverity.Info)]);
        Assert.False(infoOnly.HasDriverProblem);
        Assert.False(infoOnly.HasSoftwareWarning);
        Assert.True(infoOnly.IsAllHealthy);

        var notEvaluated = GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);
        Assert.False(notEvaluated.HasDriverProblem);
        Assert.False(notEvaluated.HasSoftwareWarning);
        Assert.False(notEvaluated.IsAllHealthy);
    }

    [Fact]
    public void 提醒模型应正确暴露可选URL()
    {
        var withBoth = Notice(GpuNoticeKind.SoftwareMissing, GpuNoticeSeverity.Warning, GpuVendor.Nvidia,
            GpuSoftwareRuleTable.NvidiaAppUrl, GpuSoftwareRuleTable.NvidiaControlPanelUrl);
        Assert.True(withBoth.HasOfficialUrl);
        Assert.True(withBoth.HasSecondaryUrl);

        var primaryOnly = Notice(GpuNoticeKind.SoftwareOutdated, GpuNoticeSeverity.Recommendation, GpuVendor.Nvidia, GpuSoftwareRuleTable.NvidiaAppUrl);
        Assert.True(primaryOnly.HasOfficialUrl);
        Assert.False(primaryOnly.HasSecondaryUrl);

        var none = Notice(GpuNoticeKind.DetectionIncomplete, GpuNoticeSeverity.Info);
        Assert.False(none.HasOfficialUrl);
    }

    [Fact]
    public void 适配器诊断模型应正确暴露厂商引导能力()
    {
        Assert.True(Adapter("RTX", GpuVendor.Nvidia).HasVendorGuide);
        Assert.False(Adapter("Some", GpuVendor.Unknown).HasVendorGuide);
        Assert.False(Adapter("Basic", GpuVendor.Microsoft).HasVendorGuide);
        Assert.False((Adapter("RTX", GpuVendor.Nvidia) with { DriverVersion = null }).HasDriverVersion);
    }

    [Fact]
    public void 规则表应按厂商给出软件检查列表且每个描述与种类一致()
    {
        Assert.Equal(
            [GpuSoftwareKind.NvidiaApp, GpuSoftwareKind.NvidiaControlPanel, GpuSoftwareKind.NvidiaGeForceExperience],
            GpuSoftwareRuleTable.KindsForVendor(GpuVendor.Nvidia));
        Assert.Equal([GpuSoftwareKind.AmdAdrenalin, GpuSoftwareKind.AmdCatalystControlCenter],
            GpuSoftwareRuleTable.KindsForVendor(GpuVendor.Amd));
        Assert.Equal(
            [GpuSoftwareKind.IntelGraphicsSoftware, GpuSoftwareKind.IntelArcControl, GpuSoftwareKind.IntelGraphicsCommandCenter, GpuSoftwareKind.IntelDriverSupportAssistant],
            GpuSoftwareRuleTable.KindsForVendor(GpuVendor.Intel));
        Assert.Empty(GpuSoftwareRuleTable.KindsForVendor(GpuVendor.Microsoft));

        foreach (var kind in GpuSoftwareRuleTable.AllKinds)
        {
            var d = GpuSoftwareRuleTable.Get(kind);
            Assert.Equal(kind, d.Kind);
            Assert.False(string.IsNullOrWhiteSpace(d.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(d.OfficialUrl));
        }

        Assert.True(GpuSoftwareRuleTable.Get(GpuSoftwareKind.IntelDriverSupportAssistant).IsOptional);
        Assert.True(GpuSoftwareRuleTable.Get(GpuSoftwareKind.NvidiaGeForceExperience).IsLegacy);
        Assert.True(GpuSoftwareRuleTable.Get(GpuSoftwareKind.IntelArcControl).IsLegacy);
        Assert.Equal(GpuComponentRole.UpdateAssistant, GpuSoftwareRuleTable.Get(GpuSoftwareKind.IntelDriverSupportAssistant).Role);
    }

    // ── 真实内容包 ─────────────────────────────────────────

    private static string? FindContentFile(string relative)
    {
        var probe = AppContext.BaseDirectory;
        for (var i = 0; i < 6 && !string.IsNullOrWhiteSpace(probe); i++)
        {
            var candidate = Path.Combine(probe, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            probe = Path.GetDirectoryName(probe.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty;
        }

        return null;
    }

    [Theory]
    [InlineData("nvidia", "Nvidia")]
    [InlineData("amd", "Amd")]
    [InlineData("intel", "Intel")]
    public void 真实内容包应加载零错误且条目完整(string file, string vendor)
    {
        var path = FindContentFile(Path.Combine("content", "guides", file + ".json"));
        if (path is null)
        {
            return; // 内容包未部署时跳过
        }

        var catalog = new GuideCatalog().LoadFromFile(path);

        Assert.Empty(catalog.LoadErrors);
        Assert.NotEmpty(catalog.All);
        Assert.All(catalog.All, e => Assert.Equal(Enum.Parse<GpuVendor>(vendor), e.Vendor));
        Assert.All(catalog.All, e =>
        {
            Assert.StartsWith("https://", e.OfficialUrl);
            if (e.SecondaryUrl is not null)
            {
                Assert.StartsWith("https://", e.SecondaryUrl);
            }

            Assert.False(string.IsNullOrWhiteSpace(e.Title));
            Assert.False(string.IsNullOrWhiteSpace(e.Body));
            Assert.False(string.IsNullOrWhiteSpace(e.Contributor));
        });
    }

    [Fact]
    public void 真实内容包应保留既有id并补充新增官方渠道条目()
    {
        var nvidiaPath = FindContentFile(Path.Combine("content", "guides", "nvidia.json"));
        var amdPath = FindContentFile(Path.Combine("content", "guides", "amd.json"));
        var intelPath = FindContentFile(Path.Combine("content", "guides", "intel.json"));
        if (nvidiaPath is null || amdPath is null || intelPath is null)
        {
            return;
        }

        var nvidia = new GuideCatalog().LoadFromFile(nvidiaPath);
        var amd = new GuideCatalog().LoadFromFile(amdPath);
        var intel = new GuideCatalog().LoadFromFile(intelPath);

        foreach (var id in new[] { "nvidia.driver", "nvidia.clean-install", "nvidia.ddu", "nvidia.panel-3d", "nvidia.gsync", "nvidia.no-mix", "nvidia.tdr" })
        {
            Assert.Contains(nvidia.All, e => e.Id == id);
        }

        foreach (var id in new[] { "amd.driver", "amd.chipset-first", "amd.ddu", "amd.adrenalin", "amd.anti-lag", "amd.no-beta", "amd.fan-curve" })
        {
            Assert.Contains(amd.All, e => e.Id == id);
        }

        foreach (var id in new[] { "intel.driver", "intel.igpu-order", "intel.ddu", "intel.arc-control", "intel.xess", "intel.wu-driver", "intel.hdr" })
        {
            Assert.Contains(intel.All, e => e.Id == id);
        }

        Assert.Contains(nvidia.All, e => e.Id == "nvidia.control-panel" && e.OfficialUrl == GpuSoftwareRuleTable.NvidiaControlPanelUrl);
        Assert.Contains(nvidia.All, e => e.Id == "nvidia.app" && e.OfficialUrl == GpuSoftwareRuleTable.NvidiaAppUrl);
        Assert.Contains(amd.All, e => e.Id == "amd.adrenalin-edition" && e.OfficialUrl == GpuSoftwareRuleTable.AmdDriverUrl);
        Assert.Contains(intel.All, e => e.Id == "intel.graphics-software" && e.OfficialUrl == GpuSoftwareRuleTable.IntelDownloadCenterUrl);
        Assert.Contains(intel.All, e => e.Id == "intel.graphics-command-center" && e.OfficialUrl == GpuSoftwareRuleTable.IntelGccStoreUrl);
        Assert.Contains(intel.All, e => e.Id == "intel.dsa" && e.OfficialUrl == GpuSoftwareRuleTable.IntelDsaUrl);
    }
}
