using LifeForEasy.Core.Hardware;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// A0.020 新增功能：硬件信息仪表盘纯逻辑（KPI 提取、分组读取完成度、安全状态构成、辅助事实）。
/// 只构造内存中的 HardwareReport，不访问 WMI/注册表，不启动 UI。
/// </summary>
public sealed class HardwareDashboardTests
{
    private static HardwareField F(
        string name,
        string value,
        HardwareCollectionStatus status = HardwareCollectionStatus.Unknown)
        => new(name, value, "test-source", status);

    private static HardwareField Ok(string name, string value)
        => F(name, value, HardwareCollectionStatus.Success);

    private static HardwareGroup Group(string key, string title, params HardwareField[] fields)
        => new(key, title, fields);

    private static HardwareReport Report(params HardwareGroup[] groups) => new(groups);

    private static HardwareReport ReportWithSecurity(params HardwareField[] fields)
        => Report(Group(HardwareReport.SecurityKey, "安全与虚拟化", fields));

    [Theory]
    [InlineData("", HardwareCollectionStatus.Unknown, HardwareDashboardFieldState.Unknown)]
    [InlineData("未知", HardwareCollectionStatus.Unknown, HardwareDashboardFieldState.Unknown)]
    [InlineData("未知", HardwareCollectionStatus.Success, HardwareDashboardFieldState.Unknown)]
    [InlineData("16", HardwareCollectionStatus.Success, HardwareDashboardFieldState.Success)]
    [InlineData("16", HardwareCollectionStatus.Unknown, HardwareDashboardFieldState.Success)]
    [InlineData("权限不足", HardwareCollectionStatus.PermissionDenied, HardwareDashboardFieldState.PermissionDenied)]
    [InlineData("组件不可用", HardwareCollectionStatus.ComponentUnavailable, HardwareDashboardFieldState.CollectionFailure)]
    [InlineData("查询失败", HardwareCollectionStatus.QueryFailed, HardwareDashboardFieldState.CollectionFailure)]
    [InlineData("采集失败", HardwareCollectionStatus.Failed, HardwareDashboardFieldState.CollectionFailure)]
    [InlineData("未检测到 TPM", HardwareCollectionStatus.NotFound, HardwareDashboardFieldState.NotFound)]
    public void 字段应按有效状态分类为成功未检测未知权限不足与采集异常(
        string value,
        HardwareCollectionStatus status,
        HardwareDashboardFieldState expected)
    {
        Assert.Equal(expected, HardwareDashboard.Classify(F("字段", value, status)));
    }

    [Fact]
    public void 尚未检测时汇总与图表为空且KPI显示占位与尚未检测()
    {
        var summary = HardwareDashboard.BuildSummary(null);

        Assert.Equal(0, summary.GroupCount);
        Assert.Equal(0, summary.TotalFields);
        Assert.Equal(0, summary.ReadableFields);
        Assert.Equal(0d, summary.ReadableRatio);
        Assert.Empty(HardwareDashboard.BuildGroupProgress(null));
        Assert.Empty(HardwareDashboard.BuildFacts(null));
        Assert.Equal(0, HardwareDashboard.BuildSecurityBreakdown(null).Total);

        var kpis = HardwareDashboard.BuildKpis(null);
        Assert.Equal(4, kpis.Count);
        Assert.All(kpis, kpi =>
        {
            Assert.Equal("—", kpi.Value);
            Assert.Equal("尚未检测", kpi.StatusText);
            Assert.Equal(HardwareDashboardTone.Neutral, kpi.Tone);
        });
    }

    [Fact]
    public void 空报告的字段全部视为未知且不编造可读比例()
    {
        var report = HardwareReport.Empty;
        var summary = HardwareDashboard.BuildSummary(report);

        Assert.Equal(report.Groups.Count, summary.GroupCount);
        Assert.True(summary.TotalFields > 0);
        Assert.Equal(0, summary.ReadableFields);
        Assert.Equal(summary.TotalFields, summary.UnknownFields);
        Assert.Equal(0, summary.PermissionDeniedFields);
        Assert.Equal(0, summary.FailureFields);
        Assert.Equal(0d, summary.ReadableRatio);

        var progress = HardwareDashboard.BuildGroupProgress(report);
        Assert.Equal(report.Groups.Count, progress.Count);
        Assert.All(progress, item =>
        {
            Assert.Equal(0, item.ReadableCount);
            Assert.Equal(item.TotalCount, item.UnknownCount);
            Assert.Equal(0d, item.Ratio);
        });

        var kpis = HardwareDashboard.BuildKpis(report);
        Assert.All(kpis, kpi => Assert.NotEqual("尚未检测", kpi.StatusText));

        // 空的 HardwareReport 仍保留 7 个安全字段（全为空/未知）：已启用 0 / 7，状态为含未知项。
        var security = kpis.Single(k => k.Key == HardwareDashboard.SecurityEnabledKpiKey);
        Assert.Equal("0 / 7", security.Value);
        Assert.Equal("含未知项", security.StatusText);
        Assert.Equal(HardwareDashboardTone.Neutral, security.Tone);
    }

    [Fact]
    public void 分组完成度应按可读字段与未读字段统计并给出比例()
    {
        var report = Report(
            Group(
                HardwareReport.ProcessorKey,
                "处理器",
                Ok("型号", "Test CPU"),
                F("逻辑处理器数", "", HardwareCollectionStatus.Unknown)),
            Group(
                HardwareReport.SecurityKey,
                "安全与虚拟化",
                Ok("安全启动", "已启用"),
                F("TPM 版本", "权限不足", HardwareCollectionStatus.PermissionDenied),
                F("设备加密 / BitLocker", "查询失败", HardwareCollectionStatus.QueryFailed),
                F("Hyper-V", "未检测到设备", HardwareCollectionStatus.NotFound)));

        var progress = HardwareDashboard.BuildGroupProgress(report);

        Assert.Equal(2, progress.Count);
        Assert.Equal(HardwareReport.ProcessorKey, progress[0].Key);
        Assert.Equal("处理器", progress[0].Title);
        Assert.Equal(1, progress[0].ReadableCount);
        Assert.Equal(2, progress[0].TotalCount);
        Assert.Equal(1, progress[0].UnknownCount);
        Assert.Equal(0.5d, progress[0].Ratio);

        Assert.Equal(HardwareReport.SecurityKey, progress[1].Key);
        Assert.Equal(2, progress[1].ReadableCount); // 已启用 + 未检测到（查询成功，有明确结果）
        Assert.Equal(4, progress[1].TotalCount);
        Assert.Equal(1, progress[1].PermissionDeniedCount);
        Assert.Equal(1, progress[1].FailureCount);
        Assert.Equal(0.5d, progress[1].Ratio);

        var summary = HardwareDashboard.BuildSummary(report);
        Assert.Equal(2, summary.GroupCount);
        Assert.Equal(6, summary.TotalFields);
        Assert.Equal(3, summary.ReadableFields);
        Assert.Equal(1, summary.UnknownFields);
        Assert.Equal(1, summary.PermissionDeniedFields);
        Assert.Equal(1, summary.FailureFields);
        Assert.Equal(3d / 6d, summary.ReadableRatio);
    }

    [Fact]
    public void 分组没有字段时进度为零且不除零()
    {
        var report = Report(Group(HardwareReport.DisplayKey, "显示"));

        var progress = HardwareDashboard.BuildGroupProgress(report);
        var item = Assert.Single(progress);

        Assert.Equal(0, item.TotalCount);
        Assert.Equal(0, item.ReadableCount);
        Assert.Equal(0d, item.Ratio);
    }

    [Theory]
    [InlineData("已启用", true)]
    [InlineData("已启用、已激活、已拥有", true)]
    [InlineData("已启用但未运行", false)]
    [InlineData("已关闭", false)]
    [InlineData("未知", false)]
    [InlineData("", false)]
    [InlineData((string?)null, false)]
    public void 已启用但未运行不应计为已启用项(string? value, bool expected)
    {
        Assert.Equal(expected, HardwareDashboard.IsSecurityEnabledValue(value));
    }

    [Fact]
    public void 安全状态构成应分别统计已启用已关闭未知权限不足与采集异常()
    {
        var report = ReportWithSecurity(
            Ok("安全启动", "已启用"),
            Ok("TPM 状态", "已启用、已激活、已拥有"),
            Ok("Hyper-V", "已关闭"),
            F("VBS", "未知", HardwareCollectionStatus.Unknown),
            Ok("CPU 虚拟化（VT-x / SVM）", "已启用但未运行"),
            F("TPM 版本", "权限不足", HardwareCollectionStatus.PermissionDenied),
            F("设备加密 / BitLocker", "查询失败", HardwareCollectionStatus.QueryFailed),
            F("某设备", "未检测到 TPM", HardwareCollectionStatus.NotFound));

        var breakdown = HardwareDashboard.BuildSecurityBreakdown(report);

        Assert.Equal(2, breakdown.Enabled);
        Assert.Equal(1, breakdown.Disabled);
        Assert.Equal(3, breakdown.Unknown); // 未知 + 已启用但未运行 + 未检测到设备
        Assert.Equal(1, breakdown.PermissionDenied);
        Assert.Equal(1, breakdown.Failure);
        Assert.Equal(8, breakdown.Total);
        Assert.Equal(2d / 8d, breakdown.RatioOf(breakdown.Enabled));
        Assert.Equal(1d / 8d, breakdown.RatioOf(breakdown.Disabled));
        Assert.Equal(0d, new HardwareDashboardSecurityBreakdown(0, 0, 0, 0, 0, 0).RatioOf(1));
    }

    [Fact]
    public void KPI应固定返回四张且键唯一()
    {
        var kpis = HardwareDashboard.BuildKpis(HardwareReport.Empty);

        Assert.Equal(4, kpis.Count);
        Assert.Equal(
            new[]
            {
                HardwareDashboard.LogicalProcessorsKpiKey,
                HardwareDashboard.MemoryTotalKpiKey,
                HardwareDashboard.DedicatedVideoMemoryKpiKey,
                HardwareDashboard.SecurityEnabledKpiKey,
            },
            kpis.Select(k => k.Key).ToArray());
    }

    [Fact]
    public void KPI应从真实字段提取逻辑处理器与内存容量()
    {
        var report = Report(
            Group(
                HardwareReport.ProcessorKey,
                "处理器",
                Ok("型号", "Test CPU"),
                Ok("逻辑处理器数", "16")),
            Group(
                HardwareReport.MemoryKey,
                "内存",
                Ok("总容量", "32 GB")));

        var kpis = HardwareDashboard.BuildKpis(report);
        var cpu = kpis.Single(k => k.Key == HardwareDashboard.LogicalProcessorsKpiKey);
        var memory = kpis.Single(k => k.Key == HardwareDashboard.MemoryTotalKpiKey);

        Assert.Equal("逻辑处理器", cpu.Title);
        Assert.Equal("16", cpu.Value);
        Assert.Equal("已读取", cpu.StatusText);
        Assert.Equal(HardwareDashboardTone.Positive, cpu.Tone);
        Assert.Contains("逻辑处理器数", cpu.Caption);

        Assert.Equal("内存总容量", memory.Title);
        Assert.Equal("32 GB", memory.Value);
        Assert.Equal("已读取", memory.StatusText);
        Assert.Equal(HardwareDashboardTone.Positive, memory.Tone);
        Assert.Contains("总容量", memory.Caption);
    }

    [Fact]
    public void 权限不足字段的KPI应保留原值并显示权限不足红色状态()
    {
        var report = Report(
            Group(
                HardwareReport.ProcessorKey,
                "处理器",
                F("逻辑处理器数", "权限不足", HardwareCollectionStatus.PermissionDenied)));

        var cpu = HardwareDashboard.BuildKpis(report)
            .Single(k => k.Key == HardwareDashboard.LogicalProcessorsKpiKey);

        Assert.Equal("权限不足", cpu.Value);
        Assert.Equal("权限不足", cpu.StatusText);
        Assert.Equal(HardwareDashboardTone.Negative, cpu.Tone);
    }

    [Fact]
    public void 采集异常字段的KPI应显示采集异常与红色状态()
    {
        var report = Report(
            Group(
                HardwareReport.MemoryKey,
                "内存",
                F("总容量", "查询失败", HardwareCollectionStatus.QueryFailed)));

        var memory = HardwareDashboard.BuildKpis(report)
            .Single(k => k.Key == HardwareDashboard.MemoryTotalKpiKey);

        Assert.Equal("查询失败", memory.Value);
        Assert.Equal("采集异常", memory.StatusText);
        Assert.Equal(HardwareDashboardTone.Negative, memory.Tone);
    }

    [Fact]
    public void 显卡专用显存KPI应优先独立显卡并标注显卡名称()
    {
        var report = Report(Group(
            HardwareReport.DisplayKey,
            "显示",
            Ok("显卡 1 · 名称", "Intel(R) UHD Graphics"),
            Ok("显卡 1 · 类型", "集成显卡"),
            Ok("显卡 1 · 专用显存", "128 MB"),
            Ok("显卡 2 · 名称", "NVIDIA GeForce RTX 4060"),
            Ok("显卡 2 · 类型", "独立显卡"),
            Ok("显卡 2 · 专用显存", "8 GB"),
            Ok("显示器 · 名称", "Test Monitor")));

        var kpi = HardwareDashboard.BuildKpis(report)
            .Single(k => k.Key == HardwareDashboard.DedicatedVideoMemoryKpiKey);

        Assert.Equal("显卡专用显存", kpi.Title);
        Assert.Equal("8 GB", kpi.Value);
        Assert.Equal("已读取", kpi.StatusText);
        Assert.Equal(HardwareDashboardTone.Positive, kpi.Tone);
        Assert.Contains("NVIDIA GeForce RTX 4060", kpi.Caption);
    }

    [Fact]
    public void 没有独立显卡时应使用首个可用显卡的专用显存()
    {
        var report = Report(Group(
            HardwareReport.DisplayKey,
            "显示",
            Ok("显卡 · 名称", "Intel(R) Iris(R) Xe Graphics"),
            Ok("显卡 · 类型", "集成显卡"),
            Ok("显卡 · 专用显存", "128 MB")));

        var kpi = HardwareDashboard.BuildKpis(report)
            .Single(k => k.Key == HardwareDashboard.DedicatedVideoMemoryKpiKey);

        Assert.Equal("128 MB", kpi.Value);
        Assert.Equal("已读取", kpi.StatusText);
        Assert.Equal(HardwareDashboardTone.Positive, kpi.Tone);
        Assert.Contains("Intel(R) Iris(R) Xe Graphics", kpi.Caption);
    }

    [Fact]
    public void 没有显卡字段时显卡显存KPI应为未知灰色()
    {
        var report = Report(Group(
            HardwareReport.DisplayKey,
            "显示",
            Ok("显示器 · 名称", "Test Monitor")));

        var kpi = HardwareDashboard.BuildKpis(report)
            .Single(k => k.Key == HardwareDashboard.DedicatedVideoMemoryKpiKey);

        Assert.Equal("未知", kpi.Value);
        Assert.Equal("未知", kpi.StatusText);
        Assert.Equal(HardwareDashboardTone.Neutral, kpi.Tone);
        Assert.DoesNotContain("Test Monitor", kpi.Caption);
    }

    [Fact]
    public void 安全项KPI应统计已启用数并按未知权限不足与异常给出状态()
    {
        var readable = ReportWithSecurity(
            Ok("安全启动", "已启用"),
            Ok("Hyper-V", "已关闭"),
            F("VBS", "未知", HardwareCollectionStatus.Unknown));
        var readableKpi = HardwareDashboard.BuildKpis(readable)
            .Single(k => k.Key == HardwareDashboard.SecurityEnabledKpiKey);
        Assert.Equal("1 / 3", readableKpi.Value);
        Assert.Equal("含未知项", readableKpi.StatusText);
        Assert.Equal(HardwareDashboardTone.Neutral, readableKpi.Tone);

        var denied = ReportWithSecurity(
            Ok("安全启动", "已启用"),
            F("TPM 版本", "权限不足", HardwareCollectionStatus.PermissionDenied));
        var deniedKpi = HardwareDashboard.BuildKpis(denied)
            .Single(k => k.Key == HardwareDashboard.SecurityEnabledKpiKey);
        Assert.Equal("1 / 2", deniedKpi.Value);
        Assert.Equal("权限不足", deniedKpi.StatusText);
        Assert.Equal(HardwareDashboardTone.Negative, deniedKpi.Tone);

        var failure = ReportWithSecurity(
            Ok("安全启动", "已启用"),
            F("TPM 版本", "组件不可用", HardwareCollectionStatus.ComponentUnavailable));
        var failureKpi = HardwareDashboard.BuildKpis(failure)
            .Single(k => k.Key == HardwareDashboard.SecurityEnabledKpiKey);
        Assert.Equal("1 / 2", failureKpi.Value);
        Assert.Equal("采集异常", failureKpi.StatusText);
        Assert.Equal(HardwareDashboardTone.Negative, failureKpi.Tone);

        var normal = ReportWithSecurity(
            Ok("安全启动", "已启用"),
            Ok("Hyper-V", "已关闭"));
        var normalKpi = HardwareDashboard.BuildKpis(normal)
            .Single(k => k.Key == HardwareDashboard.SecurityEnabledKpiKey);
        Assert.Equal("1 / 2", normalKpi.Value);
        Assert.Equal("已读取", normalKpi.StatusText);
        Assert.Equal(HardwareDashboardTone.Positive, normalKpi.Tone);
    }

    [Fact]
    public void 辅助事实应展示真实分组数读取进度系统版本架构启动模式与内存插槽()
    {
        var report = Report(
            Group(
                HardwareReport.SystemKey,
                "系统",
                Ok("显示版本", "24H2"),
                Ok("版本号", "26100"),
                Ok("系统架构", "X64"),
                Ok("启动模式", "UEFI")),
            Group(
                HardwareReport.MemoryKey,
                "内存",
                Ok("插槽总数", "2"),
                Ok("已用插槽", "2")));

        var facts = HardwareDashboard.BuildFacts(report);

        Assert.Equal(6, facts.Count);
        Assert.Equal(new HardwareDashboardFact("硬件分组", "2 个"), facts[0]);
        Assert.Equal(new HardwareDashboardFact("已读取字段", "6 / 6"), facts[1]);
        Assert.Equal(new HardwareDashboardFact("系统版本", "24H2（26100）"), facts[2]);
        Assert.Equal(new HardwareDashboardFact("系统架构", "X64"), facts[3]);
        Assert.Equal(new HardwareDashboardFact("启动模式", "UEFI"), facts[4]);
        Assert.Equal(new HardwareDashboardFact("内存插槽", "2 / 2"), facts[5]);
    }

    [Fact]
    public void 辅助事实在显示版本缺失时回退版本号并在缺值时显示未知()
    {
        var report = Report(
            Group(
                HardwareReport.SystemKey,
                "系统",
                F("显示版本", "", HardwareCollectionStatus.Unknown),
                Ok("版本号", "26100")),
            Group(HardwareReport.MemoryKey, "内存"));

        var facts = HardwareDashboard.BuildFacts(report);
        var map = facts.ToDictionary(f => f.Label, f => f.Value);

        Assert.Equal("26100", map["系统版本"]);
        Assert.Equal("未知", map["系统架构"]);
        Assert.Equal("未知", map["启动模式"]);
        Assert.Equal("未知", map["内存插槽"]);
        Assert.Equal("1 / 2", map["已读取字段"]);
    }
}
