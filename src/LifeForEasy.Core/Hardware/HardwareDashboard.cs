namespace LifeForEasy.Core.Hardware;

/// <summary>硬件信息仪表盘中单个字段的读取状态分类（与界面配色解耦的纯逻辑）。</summary>
public enum HardwareDashboardFieldState
{
    /// <summary>已读取到有效的字段值。</summary>
    Success = 0,

    /// <summary>查询成功但没有检测到对应设备或项目（例如“未检测到 TPM”）。</summary>
    NotFound = 1,

    /// <summary>值缺失、值为“未知”或尚未检测。</summary>
    Unknown = 2,

    /// <summary>接口存在但当前权限被拒绝。</summary>
    PermissionDenied = 3,

    /// <summary>采集组件不可用、WMI 查询失败或其它采集异常。</summary>
    CollectionFailure = 4,
}

/// <summary>仪表盘状态色调：绿=正常，红=异常/权限不足，灰=未知/中性。</summary>
public enum HardwareDashboardTone
{
    /// <summary>正常/成功（绿）。</summary>
    Positive = 0,

    /// <summary>异常或权限不足（红）。</summary>
    Negative = 1,

    /// <summary>未知或中性（灰）。</summary>
    Neutral = 2,
}

/// <summary>
/// 仪表盘的一张 KPI 卡：只包含指标名称、数值、真实状态 chip 与一行来源说明。
/// 不包含变化率、使用率、温度等报告中不存在的指标。
/// </summary>
/// <param name="Key">稳定的指标键。</param>
/// <param name="Title">指标名称。</param>
/// <param name="Value">取自真实字段的数值；尚未检测时为“—”，字段缺失时为“未知”。</param>
/// <param name="StatusText">真实状态 chip 文案（已读取/未知/权限不足/采集异常/尚未检测等）。</param>
/// <param name="Tone">状态色调（绿/红/灰）。</param>
/// <param name="Caption">第三行灰色来源说明。</param>
public sealed record HardwareDashboardKpi(
    string Key,
    string Title,
    string Value,
    string StatusText,
    HardwareDashboardTone Tone,
    string Caption);

/// <summary>一个分组的字段读取进度：已读取字段数 / 总字段数。</summary>
public sealed record HardwareDashboardGroupProgress(
    string Key,
    string Title,
    int ReadableCount,
    int TotalCount,
    int UnknownCount,
    int PermissionDeniedCount,
    int FailureCount)
{
    /// <summary>可读字段占比（0~1）；分组无字段时为 0，不产生除零。</summary>
    public double Ratio => TotalCount > 0 ? (double)ReadableCount / TotalCount : 0d;
}

/// <summary>
/// 安全与虚拟化分组按状态构成的统计（固定 5 类）：
/// 已启用 / 已关闭 / 未知或其他 / 权限不足 / 采集异常。
/// </summary>
public sealed record HardwareDashboardSecurityBreakdown(
    int Enabled,
    int Disabled,
    int Unknown,
    int PermissionDenied,
    int Failure,
    int Total)
{
    /// <summary>某类占分组总字段数的比例（0~1）；总数为 0 时为 0。</summary>
    public double RatioOf(int count) => Total > 0 ? (double)count / Total : 0d;
}

/// <summary>整份报告的字段读取汇总。</summary>
public sealed record HardwareDashboardSummary(
    int GroupCount,
    int TotalFields,
    int ReadableFields,
    int UnknownFields,
    int PermissionDeniedFields,
    int FailureFields)
{
    /// <summary>可读字段占比（0~1）；总数为 0 时为 0。</summary>
    public double ReadableRatio => TotalFields > 0 ? (double)ReadableFields / TotalFields : 0d;
}

/// <summary>辅助信息卡中的一条真实事实（标签 + 原值，缺失显示“未知”）。</summary>
public sealed record HardwareDashboardFact(string Label, string Value);

/// <summary>
/// 硬件信息仪表盘的纯逻辑：只从 <see cref="HardwareReport"/> 已采集的真实字段推导 KPI、
/// 分组读取完成度与安全状态分布，不读取系统接口、不估算、不编造任何报告中不存在的指标。
/// </summary>
public static class HardwareDashboard
{
    /// <summary>KPI：逻辑处理器。</summary>
    public const string LogicalProcessorsKpiKey = "logical-processors";

    /// <summary>KPI：内存总容量。</summary>
    public const string MemoryTotalKpiKey = "memory-total";

    /// <summary>KPI：显卡专用显存。</summary>
    public const string DedicatedVideoMemoryKpiKey = "dedicated-video-memory";

    /// <summary>KPI：安全项已启用数。</summary>
    public const string SecurityEnabledKpiKey = "security-enabled";

    private const string LogicalProcessorsFieldName = "逻辑处理器数";
    private const string MemoryTotalFieldName = "总容量";
    private const string DisplayVersionFieldName = "显示版本";
    private const string BuildVersionFieldName = "版本号";
    private const string SystemArchitectureFieldName = "系统架构";
    private const string BootModeFieldName = "启动模式";
    private const string PopulatedSlotsFieldName = "已用插槽";
    private const string TotalSlotsFieldName = "插槽总数";
    private const string DedicatedVideoMemorySuffix = "专用显存";
    private const string GpuTypeSuffix = "类型";
    private const string GpuNameSuffix = "名称";
    private const string GpuFieldPrefix = "显卡";
    private const string IntegratedGraphicsText = "集成显卡";
    private const string NotRunningText = "未运行";
    private const string NotDetectedChipText = "未检测到";

    /// <summary>将单个字段按有效状态分类；值为“未知”的成功字段仍视为未知。</summary>
    public static HardwareDashboardFieldState Classify(HardwareField field)
    {
        ArgumentNullException.ThrowIfNull(field);

        var status = field.EffectiveStatus;
        if (status == HardwareCollectionStatus.PermissionDenied)
        {
            return HardwareDashboardFieldState.PermissionDenied;
        }

        if (HardwareCollectionStatusRules.IsFailure(status))
        {
            return HardwareDashboardFieldState.CollectionFailure;
        }

        if (status == HardwareCollectionStatus.NotFound)
        {
            return HardwareDashboardFieldState.NotFound;
        }

        if (status == HardwareCollectionStatus.Success
            && !field.IsMissing
            && !string.Equals(field.Value.Trim(), HardwareReport.UnknownText, StringComparison.Ordinal))
        {
            return HardwareDashboardFieldState.Success;
        }

        return HardwareDashboardFieldState.Unknown;
    }

    /// <summary>
    /// 安全项字段值是否属于“已启用”：以“已启用”开头（如“已启用”“已启用、已激活、已拥有”），
    /// 但“已启用但未运行”不算运行中的已启用项。
    /// </summary>
    public static bool IsSecurityEnabledValue(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)
            || !text.StartsWith(SecurityInfo.Enabled, StringComparison.Ordinal))
        {
            return false;
        }

        return !text.Contains(NotRunningText, StringComparison.Ordinal);
    }

    /// <summary>整份报告的字段读取汇总；report 为 null 时各项为 0。</summary>
    public static HardwareDashboardSummary BuildSummary(HardwareReport? report)
    {
        if (report is null)
        {
            return new HardwareDashboardSummary(0, 0, 0, 0, 0, 0);
        }

        var total = 0;
        var readable = 0;
        var unknown = 0;
        var denied = 0;
        var failure = 0;

        foreach (var group in report.Groups)
        {
            foreach (var field in group.Fields)
            {
                total++;
                switch (Classify(field))
                {
                    case HardwareDashboardFieldState.Success:
                    case HardwareDashboardFieldState.NotFound:
                        readable++;
                        break;
                    case HardwareDashboardFieldState.PermissionDenied:
                        denied++;
                        break;
                    case HardwareDashboardFieldState.CollectionFailure:
                        failure++;
                        break;
                    default:
                        unknown++;
                        break;
                }
            }
        }

        return new HardwareDashboardSummary(report.Groups.Count, total, readable, unknown, denied, failure);
    }

    /// <summary>各分组字段读取进度；report 为 null 时返回空列表。</summary>
    public static IReadOnlyList<HardwareDashboardGroupProgress> BuildGroupProgress(HardwareReport? report)
    {
        if (report is null)
        {
            return [];
        }

        var result = new List<HardwareDashboardGroupProgress>();
        foreach (var group in report.Groups)
        {
            var readable = 0;
            var unknown = 0;
            var denied = 0;
            var failure = 0;

            foreach (var field in group.Fields)
            {
                switch (Classify(field))
                {
                    case HardwareDashboardFieldState.Success:
                    case HardwareDashboardFieldState.NotFound:
                        readable++;
                        break;
                    case HardwareDashboardFieldState.PermissionDenied:
                        denied++;
                        break;
                    case HardwareDashboardFieldState.CollectionFailure:
                        failure++;
                        break;
                    default:
                        unknown++;
                        break;
                }
            }

            result.Add(new HardwareDashboardGroupProgress(
                group.Key,
                group.Title,
                readable,
                group.Fields.Count,
                unknown,
                denied,
                failure));
        }

        return result;
    }

    /// <summary>安全与虚拟化分组的状态构成；没有安全分组时 Total 为 0。</summary>
    public static HardwareDashboardSecurityBreakdown BuildSecurityBreakdown(HardwareReport? report)
    {
        var group = report?.Find(HardwareReport.SecurityKey);
        if (group is null)
        {
            return new HardwareDashboardSecurityBreakdown(0, 0, 0, 0, 0, 0);
        }

        var enabled = 0;
        var disabled = 0;
        var unknown = 0;
        var denied = 0;
        var failure = 0;

        foreach (var field in group.Fields)
        {
            switch (Classify(field))
            {
                case HardwareDashboardFieldState.PermissionDenied:
                    denied++;
                    break;
                case HardwareDashboardFieldState.CollectionFailure:
                    failure++;
                    break;
                case HardwareDashboardFieldState.Success:
                    if (IsSecurityEnabledValue(field.Value))
                    {
                        enabled++;
                    }
                    else if (string.Equals(field.Value.Trim(), SecurityInfo.Disabled, StringComparison.Ordinal))
                    {
                        disabled++;
                    }
                    else
                    {
                        // 其他已读到但不属于已启用/已关闭的文本（例如“已启用但未运行”“加密中”）
                        // 以及版本号类字段（如 TPM 版本 2.0），统一归入“未知/其他”，不当作已启用。
                        unknown++;
                    }

                    break;
                default:
                    // Unknown（未知/空值）与 NotFound（未检测到设备）归入“未知/其他”。
                    unknown++;
                    break;
            }
        }

        return new HardwareDashboardSecurityBreakdown(
            enabled,
            disabled,
            unknown,
            denied,
            failure,
            group.Fields.Count);
    }

    /// <summary>
    /// 从真实字段提取 4 张 KPI 卡：逻辑处理器、内存总容量、显卡专用显存、安全项已启用数。
    /// report 为 null（尚未检测）时数值为“—”且状态为“尚未检测”（灰）。
    /// </summary>
    public static IReadOnlyList<HardwareDashboardKpi> BuildKpis(HardwareReport? report)
    {
        return
        [
            BuildFieldKpi(
                LogicalProcessorsKpiKey,
                "逻辑处理器",
                "处理器分组 · 逻辑处理器数",
                report,
                HardwareReport.ProcessorKey,
                LogicalProcessorsFieldName),
            BuildFieldKpi(
                MemoryTotalKpiKey,
                "内存总容量",
                "内存分组 · 总容量",
                report,
                HardwareReport.MemoryKey,
                MemoryTotalFieldName),
            BuildVideoMemoryKpi(report),
            BuildSecurityKpi(report),
        ];
    }

    /// <summary>
    /// 辅助信息卡的事实：硬件分组数、已读取字段数、系统版本/架构/启动模式、内存插槽使用情况。
    /// 全部来自报告真实字段（或按真实字段求和），report 为 null 时返回空列表。
    /// </summary>
    public static IReadOnlyList<HardwareDashboardFact> BuildFacts(HardwareReport? report)
    {
        if (report is null)
        {
            return [];
        }

        var summary = BuildSummary(report);
        var system = report.Find(HardwareReport.SystemKey);
        var memory = report.Find(HardwareReport.MemoryKey);
        var displayVersion = GetReadableValue(system, DisplayVersionFieldName);
        var buildVersion = GetReadableValue(system, BuildVersionFieldName);

        return
        [
            new HardwareDashboardFact("硬件分组", $"{summary.GroupCount} 个"),
            new HardwareDashboardFact("已读取字段", $"{summary.ReadableFields} / {summary.TotalFields}"),
            new HardwareDashboardFact("系统版本", FormatSystemVersion(displayVersion, buildVersion)),
            new HardwareDashboardFact(
                "系统架构",
                GetReadableValue(system, SystemArchitectureFieldName) ?? HardwareReport.UnknownText),
            new HardwareDashboardFact(
                "启动模式",
                GetReadableValue(system, BootModeFieldName) ?? HardwareReport.UnknownText),
            new HardwareDashboardFact(
                "内存插槽",
                FormatMemorySlots(
                    GetReadableValue(memory, PopulatedSlotsFieldName),
                    GetReadableValue(memory, TotalSlotsFieldName))),
        ];
    }

    private static HardwareDashboardKpi BuildFieldKpi(
        string key,
        string title,
        string caption,
        HardwareReport? report,
        string groupKey,
        string fieldName)
    {
        if (report is null)
        {
            return NotDetectedKpi(key, title);
        }

        var field = FindField(report, groupKey, fieldName);
        if (field is null)
        {
            return new HardwareDashboardKpi(
                key,
                title,
                HardwareReport.UnknownText,
                "未知",
                HardwareDashboardTone.Neutral,
                caption);
        }

        var (statusText, tone) = DescribeFieldState(Classify(field));
        return new HardwareDashboardKpi(key, title, field.DisplayValue, statusText, tone, caption);
    }

    private static HardwareDashboardKpi BuildVideoMemoryKpi(HardwareReport? report)
    {
        const string title = "显卡专用显存";
        const string fallbackCaption = "显示分组 · 显卡专用显存";

        if (report is null)
        {
            return NotDetectedKpi(DedicatedVideoMemoryKpiKey, title);
        }

        var display = report.Find(HardwareReport.DisplayKey);
        var candidates = CollectVideoMemoryCandidates(display);
        if (candidates.Count == 0)
        {
            return new HardwareDashboardKpi(
                DedicatedVideoMemoryKpiKey,
                title,
                HardwareReport.UnknownText,
                "未知",
                HardwareDashboardTone.Neutral,
                fallbackCaption);
        }

        // 独立显卡优先，同类中保持报告原顺序；只展示一张显卡的专用显存，不把多张显卡的数值相加。
        var ordered = candidates.Where(c => !c.IsIntegrated)
            .Concat(candidates.Where(c => c.IsIntegrated))
            .ToList();
        VideoMemoryCandidate? best = null;
        foreach (var candidate in ordered)
        {
            if (!candidate.Field.IsMissing
                && Classify(candidate.Field) == HardwareDashboardFieldState.Success)
            {
                best = candidate;
                break;
            }
        }

        var chosen = best ?? ordered[0];
        var (statusText, tone) = DescribeFieldState(Classify(chosen.Field));
        var caption = string.IsNullOrWhiteSpace(chosen.GpuName)
            ? fallbackCaption
            : $"显示分组 · {chosen.GpuName}";

        return new HardwareDashboardKpi(
            DedicatedVideoMemoryKpiKey,
            title,
            chosen.Field.DisplayValue,
            statusText,
            tone,
            caption);
    }

    private static HardwareDashboardKpi BuildSecurityKpi(HardwareReport? report)
    {
        const string title = "安全项已启用";
        const string caption = "安全与虚拟化分组已启用项";

        if (report is null)
        {
            return NotDetectedKpi(SecurityEnabledKpiKey, title);
        }

        var breakdown = BuildSecurityBreakdown(report);
        if (breakdown.Total == 0)
        {
            return new HardwareDashboardKpi(
                SecurityEnabledKpiKey,
                title,
                HardwareReport.UnknownText,
                "未知",
                HardwareDashboardTone.Neutral,
                caption);
        }

        var value = $"{breakdown.Enabled} / {breakdown.Total}";
        if (breakdown.PermissionDenied > 0)
        {
            return new HardwareDashboardKpi(
                SecurityEnabledKpiKey, title, value, "权限不足", HardwareDashboardTone.Negative, caption);
        }

        if (breakdown.Failure > 0)
        {
            return new HardwareDashboardKpi(
                SecurityEnabledKpiKey, title, value, "采集异常", HardwareDashboardTone.Negative, caption);
        }

        if (breakdown.Unknown > 0)
        {
            return new HardwareDashboardKpi(
                SecurityEnabledKpiKey, title, value, "含未知项", HardwareDashboardTone.Neutral, caption);
        }

        return new HardwareDashboardKpi(
            SecurityEnabledKpiKey, title, value, "已读取", HardwareDashboardTone.Positive, caption);
    }

    private static HardwareDashboardKpi NotDetectedKpi(string key, string title)
        => new(
            key,
            title,
            "—",
            "尚未检测",
            HardwareDashboardTone.Neutral,
            "尚未检测硬件信息");

    private static (string Text, HardwareDashboardTone Tone) DescribeFieldState(HardwareDashboardFieldState state)
        => state switch
        {
            HardwareDashboardFieldState.Success => ("已读取", HardwareDashboardTone.Positive),
            HardwareDashboardFieldState.NotFound => (NotDetectedChipText, HardwareDashboardTone.Neutral),
            HardwareDashboardFieldState.PermissionDenied => ("权限不足", HardwareDashboardTone.Negative),
            HardwareDashboardFieldState.CollectionFailure => ("采集异常", HardwareDashboardTone.Negative),
            _ => ("未知", HardwareDashboardTone.Neutral),
        };

    private static List<VideoMemoryCandidate> CollectVideoMemoryCandidates(HardwareGroup? display)
    {
        var result = new List<VideoMemoryCandidate>();
        if (display is null)
        {
            return result;
        }

        foreach (var field in display.Fields)
        {
            // 显示分组的显卡字段形如“显卡 · 专用显存”“显卡 1 · 专用显存”；显示器字段不含“专用显存”。
            if (!field.Name.StartsWith(GpuFieldPrefix, StringComparison.Ordinal)
                || !field.Name.EndsWith(DedicatedVideoMemorySuffix, StringComparison.Ordinal))
            {
                continue;
            }

            var prefix = field.Name[..^DedicatedVideoMemorySuffix.Length];
            var typeField = display.Fields.FirstOrDefault(f =>
                string.Equals(f.Name, prefix + GpuTypeSuffix, StringComparison.Ordinal));
            var nameField = display.Fields.FirstOrDefault(f =>
                string.Equals(f.Name, prefix + GpuNameSuffix, StringComparison.Ordinal));
            var isIntegrated = typeField is not null
                               && typeField.Value.Contains(IntegratedGraphicsText, StringComparison.Ordinal);
            result.Add(new VideoMemoryCandidate(
                field,
                isIntegrated,
                nameField?.Value?.Trim() ?? string.Empty));
        }

        return result;
    }

    private static HardwareField? FindField(HardwareReport report, string groupKey, string fieldName)
        => report.Find(groupKey)?.Fields.FirstOrDefault(f =>
            string.Equals(f.Name, fieldName, StringComparison.Ordinal));

    private static string? GetReadableValue(HardwareGroup? group, string fieldName)
    {
        var field = group?.Fields.FirstOrDefault(f =>
            string.Equals(f.Name, fieldName, StringComparison.Ordinal));
        if (field is null
            || field.IsMissing
            || Classify(field) != HardwareDashboardFieldState.Success)
        {
            return null;
        }

        var value = field.Value.Trim();
        return value.Length == 0
               || string.Equals(value, HardwareReport.UnknownText, StringComparison.Ordinal)
            ? null
            : value;
    }

    private static string FormatSystemVersion(string? displayVersion, string? buildVersion)
    {
        if (displayVersion is not null && buildVersion is not null)
        {
            return string.Equals(displayVersion, buildVersion, StringComparison.Ordinal)
                ? displayVersion
                : $"{displayVersion}（{buildVersion}）";
        }

        return displayVersion ?? buildVersion ?? HardwareReport.UnknownText;
    }

    private static string FormatMemorySlots(string? populated, string? total)
    {
        if (populated is null && total is null)
        {
            return HardwareReport.UnknownText;
        }

        if (populated is not null && total is not null)
        {
            return $"{populated} / {total}";
        }

        return populated ?? $"总数 {total}";
    }

    private readonly record struct VideoMemoryCandidate(
        HardwareField Field,
        bool IsIntegrated,
        string GpuName);
}
