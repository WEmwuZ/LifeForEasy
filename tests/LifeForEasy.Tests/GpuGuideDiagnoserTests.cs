using LifeForEasy.Core.Guides;
using LifeForEasy.Core.Hardware;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// 显卡引导诊断规则（GpuGuideDiagnoser）的新增功能测试。
/// 全部输入来自构造的 GpuProbeSnapshot，不触碰真实 WMI / 注册表 / 文件系统。
/// </summary>
public sealed class GpuGuideDiagnoserTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);

    private static RawDisplayAdapter Adapter(
        string? name,
        string? pnp,
        string? driver = "32.0.32029.2010",
        int? code = 0,
        string? status = "OK",
        string? date = "20261118000000.000000+480",
        string? inf = "oem8.inf") =>
        new(name, pnp, driver, date, code, status, 3, "C:\\Windows\\System32\\DriverStore\\x\\amdxx64.dll", inf);

    private static GpuProbeSnapshot Snapshot(
        IReadOnlyList<RawDisplayAdapter>? wmi = null,
        IReadOnlyList<RawPnpDevice>? pnp = null,
        IReadOnlyList<RawRegistryAdapter>? registry = null,
        GpuProbeOutcome wmiOutcome = GpuProbeOutcome.Success,
        GpuProbeOutcome registryOutcome = GpuProbeOutcome.Success,
        IReadOnlyList<InstalledSoftwareEntry>? uninstall = null,
        IReadOnlyList<string>? paths = null,
        IReadOnlyList<string>? shortcuts = null,
        IReadOnlyList<string>? packages = null,
        IReadOnlyList<string>? roots = null,
        IReadOnlyList<GpuProbeSource>? failed = null) =>
        new(
            wmi ?? [],
            pnp ?? [],
            registry ?? [],
            wmiOutcome,
            registryOutcome,
            uninstall ?? [],
            paths ?? [],
            shortcuts ?? [],
            packages ?? [],
            roots ?? [],
            failed ?? []);

    private static RawRegistryAdapter Reg(
        string sub = "0000", string desc = "AMD Radeon RX 9070 GRE",
        string? provider = "Advanced Micro Devices, Inc.", string? version = "32.0.32029.2010",
        string? inf = "oem8.inf", string? match = @"PCI\VEN_1002&DEV_7550&SUBSYS_06291043&REV_C2",
        bool files = true) =>
        new(sub, desc, provider, version, "11-18-2026", inf, "ati2mtag_Navi48", match, "26.20.29.02", files);

    private static InstalledSoftwareEntry App(string name, string publisher, string? version = null, string? location = null)
        => new(name, publisher, version, location, GpuProbeSource.UninstallRegistry);

    private static GpuNotice? DriverNotice(GpuGuideDiagnosis d, GpuVendor vendor)
        => d.Notices.FirstOrDefault(n => n.Vendor == vendor && n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.DriverFault or GpuNoticeKind.DriverDisabled);

    private static GpuNotice? SoftwareMissing(GpuGuideDiagnosis d, GpuVendor? vendor = null)
        => d.Notices.FirstOrDefault(n => n.Kind == GpuNoticeKind.SoftwareMissing && (vendor is null || n.Vendor == vendor));

    private static GpuComponentCheck Comp(GpuGuideDiagnosis d, GpuSoftwareKind kind)
        => d.Components.First(c => c.Kind == kind);

    // ── #1 无显卡 ─────────────────────────────────────────

    [Fact]
    public void 场景01_无显卡应只给Info不产厂商告警()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(), Today);

        Assert.True(d.IsEvaluated);
        Assert.Empty(d.Adapters);
        Assert.Empty(d.Components);
        Assert.Empty(d.RelevantVendors);
        Assert.All(d.Notices, n => Assert.True(n.Severity < GpuNoticeSeverity.Warning));
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.NoGpuOrVirtual);
        Assert.False(d.HasDriverProblem);
        Assert.False(d.HasSoftwareWarning);
    }

    // ── #2 虚拟显卡 ───────────────────────────────────────

    [Theory]
    [InlineData("VMware SVGA 3D", @"PCI\VEN_15AD&DEV_0405")]
    [InlineData("VirtualBox Graphics Adapter", @"PCI\VEN_80EE&DEV_BEEE")]
    [InlineData("Microsoft Hyper-V Video", @"PCI\VEN_1414&DEV_5353")]
    [InlineData("Microsoft Remote Display Adapter", @"PCI\VEN_1414&DEV_008C")]
    [InlineData("Red Hat QXL controller", @"PCI\VEN_1B36&DEV_0100")]
    [InlineData("Red Hat VirtIO GPU DOD controller", @"PCI\VEN_1AF4&DEV_1050")]
    public void 场景02_虚拟适配器应为NotApplicable且不告警(string name, string pnp)
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(wmi: [Adapter(name, pnp)]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.NotApplicable, a.Status);
        Assert.True(a.IsVirtual || a.Status == GpuDriverStatus.NotApplicable);
        Assert.Empty(d.RelevantVendors);
        Assert.Empty(d.Components);
        Assert.DoesNotContain(d.Notices, n => n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.DriverFault or GpuNoticeKind.SoftwareMissing);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.NoGpuOrVirtual && n.Severity == GpuNoticeSeverity.Info);
    }

    [Fact]
    public void 场景02b_名称含厂商词的虚拟适配器不被误判为真卡()
    {
        // 名称被改成含 NVIDIA，但 PNP 是 VMware 虚拟厂商：以 PNP 为准，不告警。
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(wmi: [Adapter("NVIDIA Virtual Trick Adapter", @"PCI\VEN_15AD&DEV_0405")]), Today);

        Assert.Empty(d.RelevantVendors);
        Assert.Empty(d.Components);
        Assert.DoesNotContain(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
    }

    // ── #3 WARP 软件渲染器 ────────────────────────────────

    [Fact]
    public void 场景03_BasicRenderDriver应为NotApplicable且不报缺驱动()
    {
        foreach (var name in new[] { "Microsoft Basic Render Driver", "Microsoft 基本渲染驱动程序" })
        {
            var d = GpuGuideDiagnoser.Diagnose(Snapshot(wmi: [Adapter(name, @"ROOT\BASICRENDER\0000", driver: null, code: 0)]), Today);

            var a = Assert.Single(d.Adapters);
            Assert.Equal(GpuDriverStatus.NotApplicable, a.Status);
            Assert.Empty(d.RelevantVendors);
            Assert.DoesNotContain(d.Notices, n => n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.DriverFault);
        }
    }

    // ── #4 Basic Display + PNP Code 28 → Missing ──────────

    [Theory]
    [InlineData("Nvidia", @"PCI\VEN_10DE&DEV_2882&SUBSYS_00000000", "NVIDIA")]
    [InlineData("Amd", @"PCI\VEN_1002&DEV_7550", "AMD")]
    [InlineData("Intel", @"PCI\VEN_8086&DEV_56A0", "Intel")]
    public void 场景04_基础显示适配器加厂商PNP错误码28应判对应厂商缺失(string vendor, string pnp, string displayName)
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Microsoft Basic Display Adapter", @"ROOT\BASICDISPLAY\0000", driver: null, code: 32, inf: "basicdisplay.inf")],
            pnp: [new RawPnpDevice("视频控制器", pnp, 28, "Error")]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(Enum.Parse<GpuVendor>(vendor), a.Vendor);
        Assert.Equal(GpuDriverStatus.Missing, a.Status);
        Assert.Single(d.RelevantVendors);
        Assert.Equal(d.RelevantVendors[0], a.Vendor);
        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.DriverMissing);
        Assert.Equal(GpuNoticeSeverity.Critical, notice.Severity);
        Assert.Contains(displayName, notice.Title);
        Assert.Equal(GpuSoftwareRuleTable.DriverDownloadUrl(a.Vendor), notice.OfficialUrl);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
    }

    [Fact]
    public void 场景04b_中文基本显示适配器名称同样识别()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Microsoft 基本显示适配器", @"PCI\VEN_10DE&DEV_2882", driver: null, code: 28, inf: null)],
            pnp: []), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuVendor.Nvidia, a.Vendor);
        Assert.Equal(GpuDriverStatus.Missing, a.Status);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.DriverMissing && n.Vendor == GpuVendor.Nvidia);
    }

    // ── #5 Basic Display 无厂商佐证 → Unknown ──────────────

    [Fact]
    public void 场景05_仅基础显示适配器无厂商佐证应Unknown不指名厂商()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Microsoft Basic Display Adapter", @"ROOT\BASICDISPLAY\0000", driver: null, code: 0, inf: "basicdisplay.inf")],
            pnp: []), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.Unknown, a.Status);
        Assert.Empty(d.RelevantVendors);
        Assert.Empty(d.Components);
        Assert.DoesNotContain(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.All(d.Notices, n => Assert.Null(n.Vendor));
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.NoGpuOrVirtual);
    }

    [Fact]
    public void 场景05b_同厂商非显示设备的错误码28不应被当成显卡证据()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Microsoft Basic Display Adapter", @"ROOT\BASICDISPLAY\0000", driver: null, code: 0)],
            pnp: [new RawPnpDevice("NVIDIA 高保真音频", @"PCI\VEN_10DE&DEV_22BE", 28, "Error")]), Today);

        Assert.Empty(d.RelevantVendors);
        Assert.DoesNotContain(d.Notices, n => n.Vendor == GpuVendor.Nvidia);
    }

    // ── #6 Basic Display 的 PNP 直接是厂商 PCI ID ─────────

    [Fact]
    public void 场景06_BasicDisplay的PNP直接含厂商VEN应判Missing()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Microsoft Basic Display Adapter", @"PCI\VEN_10DE&DEV_2882&SUBSYS_00000000", driver: null, code: 0)]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuVendor.Nvidia, a.Vendor);
        Assert.Equal(GpuDriverStatus.Missing, a.Status);
        Assert.True(d.HasDriverProblem);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.DriverMissing && n.Vendor == GpuVendor.Nvidia);
    }

    // ── #7 NVIDIA 健康 + 全部软件缺失 ─────────────────────

    [Fact]
    public void 场景07_NVIDIA驱动健康且全部软件缺失应告警并给下载渠道()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", driver: "32.0.15.6070")]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.Healthy, a.Status);
        Assert.Equal(GpuVendor.Nvidia, a.Vendor);
        Assert.Equal(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.NvidiaApp).State);
        Assert.Equal(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.NvidiaControlPanel).State);
        Assert.Equal(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.NvidiaGeForceExperience).State);

        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.Equal(GpuNoticeSeverity.Warning, notice.Severity);
        Assert.Equal(GpuSoftwareRuleTable.NvidiaAppUrl, notice.OfficialUrl);
        Assert.Equal(GpuSoftwareRuleTable.NvidiaControlPanelUrl, notice.SecondaryUrl);
        Assert.DoesNotContain(d.Notices, n => n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.DriverFault);
    }

    // ── #8 NVIDIA App 在场（文件或卸载键） ────────────────

    [Theory]
    [InlineData("uninstall")]
    [InlineData("file")]
    public void 场景08_NVIDIAApp在场即使无独立面板也不告警缺失(string evidenceKind)
    {
        var snapshot = evidenceKind == "uninstall"
            ? Snapshot(
                wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882")],
                uninstall: [App("NVIDIA App", "NVIDIA Corporation", "11.0.0.0")],
                failed: [])
            : Snapshot(
                wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882")],
                paths: [@"C:\Program Files\NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe"]);

        var d = GpuGuideDiagnoser.Diagnose(snapshot, Today);

        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.NvidiaApp).State);
        Assert.Equal(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.NvidiaControlPanel).State);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.False(d.HasSoftwareWarning);
    }

    // ── #9 仅 NVIDIA Control Panel（UWP 包注册） ──────────

    [Fact]
    public void 场景09_仅UWP包注册的ControlPanel在场则不报缺失且可建议安装App()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882")],
            packages: ["NVIDIACorp.NVIDIAControlPanel_10.0.1.0_x64__56jybvy8sckqj"],
            roots: [@"C:\Program Files\WindowsApps\NVIDIACorp.NVIDIAControlPanel_10.0.1.0_x64__56jybvy8sckqj"]), Today);

        var panel = Comp(d, GpuSoftwareKind.NvidiaControlPanel);
        Assert.Equal(GpuComponentState.Present, panel.State);
        Assert.Contains(GpuProbeSource.AppModelRepository, panel.Evidence);
        Assert.Equal(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.NvidiaApp).State);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareRecommended && n.Severity == GpuNoticeSeverity.Recommendation);
    }

    // ── #10 仅旧 GeForce Experience ───────────────────────

    [Fact]
    public void 场景10_仅旧版GFE应建议升级NVIDIAApp而非告警缺失()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882")],
            uninstall: [App("NVIDIA GeForce Experience", "NVIDIA Corporation", "3.28.0.417")]), Today);

        var gfe = Comp(d, GpuSoftwareKind.NvidiaGeForceExperience);
        Assert.Equal(GpuComponentState.Present, gfe.State);
        Assert.True(gfe.IsLegacy);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareOutdated);
        Assert.Equal(GpuNoticeSeverity.Recommendation, notice.Severity);
        Assert.Equal(GpuSoftwareRuleTable.NvidiaAppUrl, notice.OfficialUrl);
    }

    // ── #11 NVIDIA Missing + App Present ──────────────────

    [Fact]
    public void 场景11_驱动缺失时只出驱动告警软件列表注明需驱动恢复()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: 28)],
            uninstall: [App("NVIDIA App", "NVIDIA Corporation", "11.0.0.0")]), Today);

        var notice = Assert.Single(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.Equal(GpuNoticeKind.DriverMissing, notice.Kind);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.NvidiaApp).State);
    }

    // ── #12 驱动异常 ──────────────────────────────────────

    [Theory]
    [InlineData(43)]
    [InlineData(31)]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(14)]
    public void 场景12_非零错误码应判Fault且文案含错误码不称缺失(int code)
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: code, status: "Error")]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.Fault, a.Status);
        Assert.Equal(code, a.ConfigManagerErrorCode);
        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.DriverFault);
        Assert.Equal(GpuNoticeSeverity.Warning, notice.Severity);
        Assert.Contains(code.ToString(), notice.Detail);
        Assert.DoesNotContain(d.Notices, n => n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.SoftwareMissing);
    }

    // ── #13 禁用（22）──────────────────────────────────────

    [Fact]
    public void 场景13_错误码22应为Disabled不是缺驱动也不报软件缺失()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: 22, status: "Degraded")]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.Disabled, a.Status);
        var notice = Assert.Single(d.Notices);
        Assert.Equal(GpuNoticeKind.DriverDisabled, notice.Kind);
        Assert.Equal(GpuNoticeSeverity.Warning, notice.Severity);
        Assert.Contains("22", notice.Detail);
        Assert.DoesNotContain("缺少驱动", notice.Title);
    }

    // ── #14 幽灵设备（45）──────────────────────────────────

    [Fact]
    public void 场景14_错误码45的幽灵设备应被忽略()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: 45, status: "Unknown")]), Today);

        Assert.Empty(d.Adapters);
        Assert.Empty(d.RelevantVendors);
        Assert.DoesNotContain(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.NoGpuOrVirtual);
    }

    // ── #15 双显卡 Intel 健康 + NVIDIA 缺失 ───────────────

    [Fact]
    public void 场景15_双显卡一健康一缺失应分别诊断只告警缺失厂商()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [
                Adapter("Intel(R) UHD Graphics", @"PCI\VEN_8086&DEV_A78B", driver: "32.0.101.6078"),
                Adapter("Microsoft Basic Display Adapter", @"ROOT\BASICDISPLAY\0000", driver: null, code: 0),
            ],
            pnp: [new RawPnpDevice("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", 28, "Error")],
            packages: ["AppUp.IntelGraphicsExperience_8j3eq9eme6ctt"], roots: [],
            failed: []), Today);

        Assert.Equal(2, d.Adapters.Count);
        Assert.Equal(GpuVendor.Intel, d.Adapters[0].Vendor);
        Assert.Equal(GpuDriverStatus.Healthy, d.Adapters[0].Status);
        Assert.Equal(GpuVendor.Nvidia, d.Adapters[1].Vendor);
        Assert.Equal(GpuDriverStatus.Missing, d.Adapters[1].Status);

        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.DriverMissing);
        Assert.Equal(GpuVendor.Nvidia, notice.Vendor);
        Assert.DoesNotContain(d.Notices, n => n.Vendor == GpuVendor.Intel && n.Severity >= GpuNoticeSeverity.Warning);
        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.IntelGraphicsCommandCenter).State);
    }

    // ── #16 双显卡均健康：NVIDIA 缺软件、Intel 正常 ───────

    [Fact]
    public void 场景16_双显卡均健康只有NVIDIA缺软件时只告警NVIDIA()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [
                Adapter("Intel(R) Arc(TM) Graphics", @"PCI\VEN_8086&DEV_7D55", driver: "32.0.101.7026"),
                Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882"),
            ],
            paths: [@"C:\Program Files\Intel\Intel Graphics Software\IntelGraphicsSoftware.Service.exe"]), Today);

        Assert.Equal(2, d.RelevantVendors.Length);
        Assert.Equal(GpuVendor.Intel, Comp(d, GpuSoftwareKind.IntelGraphicsSoftware).State == GpuComponentState.Present ? GpuVendor.Intel : GpuVendor.Unknown);
        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.Equal(GpuVendor.Nvidia, notice.Vendor);
        Assert.DoesNotContain(d.Notices, n => n.Vendor == GpuVendor.Intel && n.Severity >= GpuNoticeSeverity.Warning);
    }

    // ── #17 双 NVIDIA 一健康一缺失聚合一条 Critical ──────

    [Fact]
    public void 场景17_同厂商多卡缺失只产一条驱动告警厂商聚合取最差()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [
                Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: 0),
                Adapter("NVIDIA GeForce RTX 3060", @"PCI\VEN_10DE&DEV_2504", code: 28, status: "Error"),
            ]), Today);

        Assert.Equal(2, d.Adapters.Count);
        Assert.Contains(d.Adapters, a => a.Status == GpuDriverStatus.Healthy);
        Assert.Contains(d.Adapters, a => a.Status == GpuDriverStatus.Missing);
        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.DriverMissing);
        Assert.Equal(GpuVendor.Nvidia, notice.Vendor);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
    }

    // ── #18 AMD 健康 + Adrenalin 在场 ─────────────────────

    [Fact]
    public void 场景18_AMD驱动健康且面板在场应正常()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
            paths: [@"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe"],
            uninstall: [App("AMD Software", "Advanced Micro Devices, Inc.", "26.11.2")],
            shortcuts: ["AMD Software꞉ Adrenalin Edition"]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.Healthy, a.Status);
        var adrenalin = Comp(d, GpuSoftwareKind.AmdAdrenalin);
        Assert.Equal(GpuComponentState.Present, adrenalin.State);
        Assert.Contains(GpuProbeSource.FileSystem, adrenalin.Evidence);
        Assert.Contains(GpuProbeSource.StartMenu, adrenalin.Evidence);
        Assert.Equal("26.11.2", adrenalin.InstalledVersion);
        Assert.DoesNotContain(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.True(d.IsAllHealthy);
    }

    [Fact]
    public void 场景18b_AMD快捷方式含Unicode结肠U_A789仍可匹配()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
            shortcuts: ["AMD Software\uA789 Adrenalin Edition"]), Today);

        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.AmdAdrenalin).State);
    }

    // ── #19 AMD 健康 + 只有安装器/DVR/Settings → Missing ──

    [Fact]
    public void 场景19_AMD只有安装器和管理器类组件时Adrenalin应Missing并告警()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
            uninstall: [
                App("AMD DVR", "Advanced Micro Devices, Inc."),
                App("AMD Settings", "Advanced Micro Devices, Inc.", null, @"C:\Program Files\AMD\CNext\CNext\"),
                App("AMD Install Manager", "Advanced Micro Devices, Inc."),
                App("AMD WVR64", "Advanced Micro Devices, Inc."),
                App("AMD Chipset Software", "Advanced Micro Devices, Inc."),
                App("AMD User Experience Program", "Advanced Micro Devices, Inc."),
            ],
            paths: [
                @"C:\Program Files\AMD\CIM\Bin64\AMDSoftwareInstaller.exe",
                @"C:\Program Files\AMD\AMDInstallManager\AMDInstallManager.exe",
            ]), Today);

        var adrenalin = Comp(d, GpuSoftwareKind.AmdAdrenalin);
        Assert.Equal(GpuComponentState.Missing, adrenalin.State);
        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.Equal(GpuVendor.Amd, notice.Vendor);
        Assert.Equal(GpuSoftwareRuleTable.AmdDriverUrl, notice.OfficialUrl);
        Assert.Equal(GpuSoftwareRuleTable.AmdAdrenalinUrl, notice.SecondaryUrl);
    }

    [Theory]
    [InlineData("AMD Settings")]
    [InlineData("AMD DVR")]
    [InlineData("AMD Install Manager")]
    [InlineData("AMD WVR64")]
    [InlineData("AMD Chipset Software")]
    [InlineData("AMD User Experience Program")]
    [InlineData("AMD Catalyst Install Manager")]
    [InlineData("AMD Crash Defender Service")]
    public void 场景19b_AMD排除项不作为Adrenalin阳性证据(string excluded)
    {
        Assert.False(GpuGuideDiagnoser.IsAmdAdrenalinDisplay(excluded));
    }

    [Theory]
    [InlineData("AMD Software")]
    [InlineData("AMD Software: Adrenalin Edition")]
    [InlineData("AMD Software: PRO Edition")]
    public void 场景19c_AMD面板正式名称应识别为阳性(string name)
    {
        Assert.True(GpuGuideDiagnoser.IsAmdAdrenalinDisplay(name));
    }

    // ── #20 AMD Missing + Adrenalin Present ───────────────

    [Fact]
    public void 场景20_AMD驱动缺失时只出Critical软件在场也不叠加缺失告警()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550", code: 28)],
            paths: [@"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe"]), Today);

        var notice = Assert.Single(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.Equal(GpuNoticeKind.DriverMissing, notice.Kind);
        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.AmdAdrenalin).State);
    }

    // ── #21 来源读取失败 → Unknown 不降级 Missing ─────────

    [Fact]
    public void 场景21_任一适用来源失败且无阳性证据时组件应为Unknown而不告警()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
            failed: [GpuProbeSource.StartMenu]), Today);

        var adrenalin = Comp(d, GpuSoftwareKind.AmdAdrenalin);
        Assert.Equal(GpuComponentState.Unknown, adrenalin.State);
        Assert.Contains(GpuProbeSource.StartMenu, adrenalin.FailedSources);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);

        // NVIDIA 同理：AppModel 失败不应影响 NVIDIA（不适用）
        var nvidia = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882")],
            failed: [GpuProbeSource.AppModelRepository]), Today);
        Assert.Equal(GpuComponentState.Missing, Comp(nvidia, GpuSoftwareKind.NvidiaApp).State);
    }

    // ── #22 所有来源失败 → 全 Unknown 只有 Info ───────────

    [Fact]
    public void 场景22_WMI与注册表均失败时应全Unknown且无任何缺失文案()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmiOutcome: GpuProbeOutcome.AccessDenied,
            registryOutcome: GpuProbeOutcome.AccessDenied,
            failed: [GpuProbeSource.Wmi, GpuProbeSource.Registry, GpuProbeSource.UninstallRegistry,
                     GpuProbeSource.FileSystem, GpuProbeSource.AppModelRepository, GpuProbeSource.StartMenu]), Today);

        Assert.True(d.IsEvaluated);
        Assert.Empty(d.RelevantVendors);
        Assert.Empty(d.Components);
        Assert.All(d.Notices, n => Assert.True(n.Severity < GpuNoticeSeverity.Warning));
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.DetectionIncomplete && n.Severity == GpuNoticeSeverity.Info);
        Assert.DoesNotContain(d.Notices, n => n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.DriverFault or GpuNoticeKind.SoftwareMissing);
        Assert.NotNull(d.IncompleteReason);
        Assert.Equal(GpuDetectionConfidence.None, d.Confidence);
    }

    // ── #23 WMI 失败 + 注册表阳性兜底 ─────────────────────

    [Fact]
    public void 场景23_WMI失败注册表证据齐全应Healthy且注明来自注册表()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmiOutcome: GpuProbeOutcome.QueryFailed,
            registry: [Reg()],
            failed: [GpuProbeSource.Wmi]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuVendor.Amd, a.Vendor);
        Assert.Equal(GpuDriverStatus.Healthy, a.Status);
        Assert.Equal(GpuProbeSource.Registry, a.Source);
        Assert.Equal("32.0.32029.2010", a.DriverVersion);
        Assert.Equal("2026-11-18", a.DriverDate);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.DetectionIncomplete && n.Severity == GpuNoticeSeverity.Info);
        Assert.Equal(GpuDetectionConfidence.Low, d.Confidence);
    }

    [Theory]
    [InlineData(null, "32.0.0.1", "oem8.inf")]
    [InlineData("Microsoft", "32.0.0.1", "oem8.inf")]
    [InlineData("Advanced Micro Devices, Inc.", null, "oem8.inf")]
    [InlineData("Advanced Micro Devices, Inc.", "32.0.0.1", null)]
    [InlineData("Advanced Micro Devices, Inc.", "32.0.0.1", "basicdisplay.inf")]
    public void 场景23b_注册表证据不全时不判Healthy也不产Missing(string? provider, string? version, string? inf)
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmiOutcome: GpuProbeOutcome.QueryFailed,
            registry: [Reg(provider: provider, version: version, inf: inf)],
            failed: [GpuProbeSource.Wmi]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.Unknown, a.Status);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.DriverMissing);
    }

    // ── #24 WMI 成功空集合 + 注册表残留旧实例 ─────────────

    [Fact]
    public void 场景24_WMI成功为空时注册表残留实例不入结论()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [],
            registry: [Reg()]), Today);

        Assert.Empty(d.Adapters);
        Assert.Empty(d.RelevantVendors);
        Assert.Empty(d.Components);
        Assert.DoesNotContain(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.DriverMissing);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.NoGpuOrVirtual);
    }

    // ── #25 Intel 较新平台 + 三代软件全缺 → 告警 ──────────

    [Theory]
    [InlineData("Intel(R) Arc(TM) A770 Graphics")]
    [InlineData("Intel(R) Iris(R) Xe Graphics")]
    [InlineData("Intel(R) Arc(TM) Graphics")]
    public void 场景25_Intel较新平台软件全缺失应告警首选IGS(string name)
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter(name, @"PCI\VEN_8086&DEV_56A0", driver: "32.0.101.7026")]), Today);

        Assert.Equal(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.IntelGraphicsSoftware).State);
        var notice = Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.Equal(GpuVendor.Intel, notice.Vendor);
        Assert.Equal(GpuSoftwareRuleTable.IntelDownloadCenterUrl, notice.OfficialUrl);
        Assert.Equal(GpuSoftwareRuleTable.IntelIgsStoreUrl, notice.SecondaryUrl);
    }

    // ── #26 Intel 老核显保守不告警 ────────────────────────

    [Theory]
    [InlineData("Intel(R) UHD Graphics 620")]
    [InlineData("Intel(R) HD Graphics 520")]
    public void 场景26_Intel老核显软件全缺不应告警(string name)
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter(name, @"PCI\VEN_8086&DEV_5917", driver: "27.20.100.9466")]), Today);

        Assert.Equal(GpuDriverStatus.Healthy, d.Adapters[0].Status);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.DoesNotContain(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        // 老核显不判 Missing（保持 Unknown 或不告警）
        Assert.NotEqual(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.IntelGraphicsSoftware).State);
    }

    // ── #27 Intel 驱动 Missing ────────────────────────────

    [Fact]
    public void 场景27_Intel驱动缺失应Critical且不产软件告警()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0", code: 28, driver: null)]), Today);

        var notice = Assert.Single(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.Equal(GpuNoticeKind.DriverMissing, notice.Kind);
        Assert.Equal(GpuVendor.Intel, notice.Vendor);
        Assert.Equal(GpuSoftwareRuleTable.IntelDownloadCenterUrl, notice.OfficialUrl);
        Assert.Equal(GpuSoftwareRuleTable.IntelIgsStoreUrl, notice.SecondaryUrl);
    }

    // ── #28 仅 GCC 包族存在 ───────────────────────────────

    [Fact]
    public void 场景28_Intel仅GCC包族存在应Present不告警缺IGS()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0")],
            packages: ["AppUp.IntelGraphicsExperience_1.100.0.0_x64__8j3eq9eme6ctt"]), Today);

        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.IntelGraphicsCommandCenter).State);
        Assert.Equal(GpuComponentState.Missing, Comp(d, GpuSoftwareKind.IntelGraphicsSoftware).State);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
    }

    // ── #29 仅 Arc Control 存在 ───────────────────────────

    [Fact]
    public void 场景29_Intel仅ArcControl存在应Present并建议IGS()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0")],
            paths: [@"C:\Program Files\Intel\Intel Arc Control\ArcControl.exe"]), Today);

        var arc = Comp(d, GpuSoftwareKind.IntelArcControl);
        Assert.Equal(GpuComponentState.Present, arc.State);
        Assert.True(arc.IsLegacy);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareOutdated);
    }

    // ── #30 仅 DSA 存在 ───────────────────────────────────

    [Fact]
    public void 场景30_Intel仅DSA存在不把DSA当面板也不告警缺失()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0")],
            uninstall: [App("Intel® Driver & Support Assistant", "Intel", "24.1.0.0")]), Today);

        var dsa = Comp(d, GpuSoftwareKind.IntelDriverSupportAssistant);
        Assert.Equal(GpuComponentState.Present, dsa.State);
        Assert.True(dsa.IsOptional);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
    }

    // ── #31 未知厂商 ──────────────────────────────────────

    [Fact]
    public void 场景31_未知PCI厂商不产三厂商告警也不进RelevantVendors()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("Some PCI Display", @"PCI\VEN_1A2B&DEV_0001")]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuVendor.Unknown, a.Vendor);
        Assert.Empty(d.RelevantVendors);
        Assert.Empty(d.Components);
        Assert.DoesNotContain(d.Notices, n => n.Severity >= GpuNoticeSeverity.Warning);
        Assert.DoesNotContain(d.Notices, n => n.Vendor is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel);
    }

    // ── #32 未许可 ────────────────────────────────────────

    [Fact]
    public void 场景32_未许可时返回未评估且只有LicenseNotGranted提示()
    {
        var d = GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);

        Assert.False(d.IsEvaluated);
        var notice = Assert.Single(d.Notices);
        Assert.Equal(GpuNoticeKind.LicenseNotGranted, notice.Kind);
        Assert.Equal(GpuNoticeSeverity.Info, notice.Severity);
        Assert.Empty(d.Adapters);
        Assert.Empty(d.Components);
        Assert.Empty(d.RelevantVendors);
    }

    [Fact]
    public void 场景32b_诊断器显式传isEvaluated为false时不评估输入()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: 28)]), Today, isEvaluated: false);

        Assert.False(d.IsEvaluated);
        Assert.Empty(d.Adapters);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.LicenseNotGranted);
    }

    // ── #33 错误码 0 但状态 Degraded 或驱动版本为空 ───────

    [Theory]
    [InlineData("Degraded", "32.0.15.6070")]
    [InlineData("OK", null)]
    [InlineData("OK", "")]
    public void 场景33_证据不足时应Unknown不判健康也不发缺失告警(string status, string? driver)
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", driver: driver, status: status)]), Today);

        var a = Assert.Single(d.Adapters);
        Assert.Equal(GpuDriverStatus.Unknown, a.Status);
        Assert.DoesNotContain(d.Notices, n => n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.SoftwareMissing);
        Assert.Contains(d.Notices, n => n.Kind == GpuNoticeKind.DetectionIncomplete);
    }

    // ── 软件各来源正例 ────────────────────────────────────

    [Theory]
    [InlineData("uninstall")]
    [InlineData("file")]
    [InlineData("shortcut")]
    public void 软件各适用来源单独命中都应判Present_AMD(string kind)
    {
        var snapshot = kind switch
        {
            "uninstall" => Snapshot(wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
                uninstall: [App("AMD Software: Adrenalin Edition", "Advanced Micro Devices, Inc.", "26.11.2")]),
            "file" => Snapshot(wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
                paths: [@"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe"]),
            _ => Snapshot(wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
                shortcuts: ["AMD Software꞉ Adrenalin Edition"]),
        };

        var d = GpuGuideDiagnoser.Diagnose(snapshot, Today);
        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.AmdAdrenalin).State);
    }

    [Theory]
    [InlineData("uninstall")]
    [InlineData("file")]
    [InlineData("appmodel")]
    [InlineData("shortcut")]
    public void 软件各适用来源单独命中都应判Present_IGS(string kind)
    {
        var snapshot = kind switch
        {
            "uninstall" => Snapshot(wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0")],
                uninstall: [App("Intel® Graphics Software", "Intel Corporation")]),
            "file" => Snapshot(wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0")],
                paths: [@"C:\Program Files\Intel\Intel Graphics Software\IntelGraphicsSoftware.Service.exe"]),
            "appmodel" => Snapshot(wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0")],
                packages: ["Intel.IntelGraphicsSoftware_1.0.0.0_x64__abc"], roots: []),
            _ => Snapshot(wmi: [Adapter("Intel(R) Arc(TM) A770 Graphics", @"PCI\VEN_8086&DEV_56A0")],
                shortcuts: ["Intel Graphics Software"]),
        };

        var d = GpuGuideDiagnoser.Diagnose(snapshot, Today);
        Assert.Equal(GpuComponentState.Present, Comp(d, GpuSoftwareKind.IntelGraphicsSoftware).State);
    }

    [Fact]
    public void 软件来源失败无阳性证据时各厂商均为Unknown不降级()
    {
        foreach (var failed in new[]
                 {
                     GpuProbeSource.UninstallRegistry,
                     GpuProbeSource.FileSystem,
                     GpuProbeSource.AppModelRepository,
                     GpuProbeSource.StartMenu,
                 })
        {
            var nv = GpuGuideDiagnoser.Diagnose(Snapshot(
                wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882")],
                failed: [failed]), Today);

            // Control Panel 的适用来源包含 AppModel；NVIDIA App / GFE 不适用 AppModel。
            var panel = Comp(nv, GpuSoftwareKind.NvidiaControlPanel);
            Assert.Equal(GpuComponentState.Unknown, panel.State);
            Assert.Contains(failed, panel.FailedSources);
            Assert.DoesNotContain(nv.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);

            if (failed == GpuProbeSource.AppModelRepository)
            {
                // NVIDIA App / GFE：AppModel 失败不是它们的适用来源失败，仍可判定为 Missing。
                Assert.Equal(GpuComponentState.Missing, Comp(nv, GpuSoftwareKind.NvidiaApp).State);
                Assert.Equal(GpuComponentState.Missing, Comp(nv, GpuSoftwareKind.NvidiaGeForceExperience).State);
            }
            else
            {
                Assert.Equal(GpuComponentState.Unknown, Comp(nv, GpuSoftwareKind.NvidiaApp).State);
                Assert.Equal(GpuComponentState.Unknown, Comp(nv, GpuSoftwareKind.NvidiaGeForceExperience).State);
            }

            var amd = GpuGuideDiagnoser.Diagnose(Snapshot(
                wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
                failed: [failed]), Today);
            var adrenalin = Comp(amd, GpuSoftwareKind.AmdAdrenalin);
            if (failed == GpuProbeSource.AppModelRepository)
            {
                // AMD 不使用 AppModel：不适用来源失败不影响 Missing 判定。
                Assert.Equal(GpuComponentState.Missing, adrenalin.State);
            }
            else
            {
                Assert.Equal(GpuComponentState.Unknown, adrenalin.State);
                Assert.Contains(failed, adrenalin.FailedSources);
                Assert.DoesNotContain(amd.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
            }
        }
    }

    [Fact]
    public void 阳性证据存在时即使其他来源失败仍判Present()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550")],
            failed: [GpuProbeSource.UninstallRegistry, GpuProbeSource.StartMenu],
            paths: [@"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe"]), Today);

        var adrenalin = Comp(d, GpuSoftwareKind.AmdAdrenalin);
        Assert.Equal(GpuComponentState.Present, adrenalin.State);
        Assert.Equal(GpuProbeSource.FileSystem, adrenalin.StrongestEvidence);
        Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
    }

    // ── 排序与 URL ────────────────────────────────────────

    [Fact]
    public void 提醒排序应为Critical先于Warning再Recommendation再Info()
    {
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [
                Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: 28),
                Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550"),
            ]), Today);

        var severities = d.Notices.Select(n => (int)n.Severity).ToList();
        Assert.Equal(severities.OrderByDescending(s => s), severities);
        // NVIDIA 驱动缺失（Critical）必须在 AMD 软件缺失（Warning）之前。
        var nvidiaIndex = d.Notices.ToList().FindIndex(n => n.Kind == GpuNoticeKind.DriverMissing);
        var amdIndex = d.Notices.ToList().FindIndex(n => n.Kind == GpuNoticeKind.SoftwareMissing);
        Assert.True(nvidiaIndex >= 0 && amdIndex > nvidiaIndex);
    }

    [Fact]
    public void 同一厂商驱动非健康时不输出SoftwareMissing()
    {
        foreach (var code in new int?[] { 28, 22, 31, 43, 10 })
        {
            var d = GpuGuideDiagnoser.Diagnose(Snapshot(
                wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", code: code)]), Today);

            Assert.DoesNotContain(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
        }

        // 驱动 Unknown（DriverVersion 空）同理。
        var unknown = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882", driver: null)]), Today);
        Assert.DoesNotContain(unknown.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing);
    }

    [Fact]
    public void 所有规则表URL应为Https且属于官方域名()
    {
        string[] allowedHosts =
        [
            "www.nvidia.cn", "www.nvidia.com", "www.amd.com", "www.intel.cn", "www.intel.com",
            "apps.microsoft.com", "www.microsoft.com", "www.wagnardsoft.com",
        ];

        foreach (var kind in GpuSoftwareRuleTable.AllKinds)
        {
            var d = GpuSoftwareRuleTable.Get(kind);
            Assert.True(Uri.TryCreate(d.OfficialUrl, UriKind.Absolute, out var uri), $"{kind} OfficialUrl 无效");
            Assert.Equal("https", uri!.Scheme);
            Assert.Contains(uri.Host, allowedHosts);
            if (!string.IsNullOrWhiteSpace(d.SecondaryUrl))
            {
                Assert.True(Uri.TryCreate(d.SecondaryUrl, UriKind.Absolute, out var second));
                Assert.Equal("https", second!.Scheme);
                Assert.Contains(second.Host, allowedHosts);
            }
        }

        foreach (var vendor in new[] { GpuVendor.Nvidia, GpuVendor.Amd, GpuVendor.Intel })
        {
            var url = GpuSoftwareRuleTable.DriverDownloadUrl(vendor);
            Assert.True(Uri.TryCreate(url, UriKind.Absolute, out var uri));
            Assert.Equal("https", uri!.Scheme);
            Assert.Contains(uri.Host, allowedHosts);
        }
    }

    [Fact]
    public void 规则表URL与调研报告2_6表一致()
    {
        Assert.Equal("https://www.nvidia.cn/geforce/drivers/", GpuSoftwareRuleTable.DriverDownloadUrl(GpuVendor.Nvidia));
        Assert.Equal("https://www.nvidia.cn/software/nvidia-app/", GpuSoftwareRuleTable.NvidiaAppUrl);
        Assert.Equal("https://apps.microsoft.com/detail/9nf8h0h7wmlt", GpuSoftwareRuleTable.NvidiaControlPanelUrl);
        Assert.Equal("https://www.amd.com/zh-cn/support/download/drivers.html", GpuSoftwareRuleTable.DriverDownloadUrl(GpuVendor.Amd));
        Assert.Equal("https://www.amd.com/zh-cn/products/software/adrenalin.html", GpuSoftwareRuleTable.AmdAdrenalinUrl);
        Assert.Equal("https://www.intel.cn/content/www/cn/zh/download-center/home.html", GpuSoftwareRuleTable.DriverDownloadUrl(GpuVendor.Intel));
        Assert.Equal("https://www.intel.cn/content/www/cn/zh/support/detect.html", GpuSoftwareRuleTable.IntelDsaUrl);
        Assert.Equal("https://apps.microsoft.com/detail/9p8k5g2mww6z", GpuSoftwareRuleTable.IntelIgsStoreUrl);
        Assert.Equal("https://apps.microsoft.com/detail/9plfnlnt3g5g", GpuSoftwareRuleTable.IntelGccStoreUrl);
    }

    [Fact]
    public void 双显卡下同一厂商一缺一健康时只产一条软件告警且其他厂商正常()
    {
        // NVIDIA 两张卡都健康、AMD 一张健康：各自软件缺失 → 每条厂商各一条。
        var d = GpuGuideDiagnoser.Diagnose(Snapshot(
            wmi: [
                Adapter("NVIDIA GeForce RTX 4060", @"PCI\VEN_10DE&DEV_2882"),
                Adapter("NVIDIA GeForce RTX 3060", @"PCI\VEN_10DE&DEV_2504"),
                Adapter("AMD Radeon RX 9070 GRE", @"PCI\VEN_1002&DEV_7550"),
            ]), Today);

        Assert.Equal(2, d.RelevantVendors.Length);
        var nvidiaNotices = d.Notices.Where(n => n.Kind == GpuNoticeKind.SoftwareMissing && n.Vendor == GpuVendor.Nvidia).ToList();
        Assert.Single(nvidiaNotices);
        Assert.Single(d.Notices, n => n.Kind == GpuNoticeKind.SoftwareMissing && n.Vendor == GpuVendor.Amd);
    }
}
