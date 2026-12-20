using LifeForEasy.Core.Hardware;

namespace LifeForEasy.Core.Guides;

/// <summary>建议操作的类型。</summary>
public enum GpuAdviceKind
{
    /// <summary>显卡驱动未安装，建议安装驱动。</summary>
    Driver = 0,

    /// <summary>厂商软件未安装，建议安装对应软件。</summary>
    Software = 1,
}

/// <summary>一条“建议操作”：只由“未安装”的驱动或软件生成，带官方链接。</summary>
public sealed record GpuGuideAdvice(
    GpuAdviceKind Kind,
    GpuVendor Vendor,
    GpuSoftwareKind? SoftwareKind,
    string Title,
    string Detail,
    string? OfficialUrl,
    string? SecondaryUrl,
    bool IsOptional = false,
    bool IsLegacy = false)
{
    public bool HasOfficialUrl => !string.IsNullOrWhiteSpace(OfficialUrl);

    public bool HasSecondaryUrl => !string.IsNullOrWhiteSpace(SecondaryUrl);
}

/// <summary>
/// 显卡引导“建议操作”规划（A0.020-fix2）：根据诊断得到的安装状态生成建议。
///   - 常规模式：只给“未安装”的项——适配器状态为 Missing 的厂商驱动，
///     以及组件状态为 Missing 且非旧形态的厂商软件；已安装的软件不会出现在建议里；
///   - 开发者调试模拟模式（showAll = true）：展示该厂商全部软件组件（含已安装/旧形态），
///     用于“建议内容展示全部”的调试展示。
/// </summary>
public static class GpuGuideAdvicePlanner
{
    public static IReadOnlyList<GpuGuideAdvice> Build(GpuGuideDiagnosis? diagnosis, bool showAll = false)
    {
        if (diagnosis is null || !diagnosis.IsEvaluated)
        {
            return [];
        }

        var result = new List<GpuGuideAdvice>();

        foreach (var vendor in diagnosis.RelevantVendors)
        {
            if (diagnosis.Adapters.Any(a => a.Vendor == vendor && a.Status == GpuDriverStatus.Missing))
            {
                var notice = diagnosis.Notices.FirstOrDefault(
                    n => n.Vendor == vendor && n.Kind == GpuNoticeKind.DriverMissing);
                var official = notice?.OfficialUrl;
                if (string.IsNullOrWhiteSpace(official))
                {
                    official = GpuSoftwareRuleTable.DriverDownloadUrl(vendor);
                }

                var secondary = notice?.SecondaryUrl;
                if (string.IsNullOrWhiteSpace(secondary))
                {
                    secondary = GpuSoftwareRuleTable.DriverDownloadUrlSecondary(vendor);
                }

                result.Add(new GpuGuideAdvice(
                    GpuAdviceKind.Driver,
                    vendor,
                    null,
                    $"安装 {VendorName(vendor)} 显卡驱动",
                    notice?.Detail
                    ?? $"检测到 {VendorName(vendor)} 显卡，但未安装显卡驱动。建议从官方渠道下载并安装驱动；笔记本优先使用 OEM 厂商提供的驱动。",
                    string.IsNullOrWhiteSpace(official) ? null : official,
                    string.IsNullOrWhiteSpace(secondary) ? null : secondary));
            }
        }

        foreach (var vendor in diagnosis.RelevantVendors)
        {
            foreach (var component in diagnosis.Components.Where(c => c.Vendor == vendor))
            {
                if (!showAll)
                {
                    if (component.State != GpuComponentState.Missing || component.IsLegacy)
                    {
                        continue;
                    }
                }

                var suffix = component.IsLegacy
                    ? "（旧形态，已被新版取代，仅调试展示）"
                    : component.IsOptional ? "（可选组件）" : string.Empty;
                var detail = showAll
                    ? $"当前状态：{StateText(component.State)}{suffix}。开发者调试模式展示全部建议内容。"
                    : $"未安装{suffix}，建议从官方渠道获取并安装。";

                result.Add(new GpuGuideAdvice(
                    GpuAdviceKind.Software,
                    vendor,
                    component.Kind,
                    $"安装 {component.DisplayName}",
                    detail,
                    string.IsNullOrWhiteSpace(component.OfficialUrl) ? null : component.OfficialUrl,
                    string.IsNullOrWhiteSpace(component.SecondaryUrl) ? null : component.SecondaryUrl,
                    component.IsOptional,
                    component.IsLegacy));
            }
        }

        return result;
    }

    private static string VendorName(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        _ => string.Empty,
    };

    private static string StateText(GpuComponentState state) => state switch
    {
        GpuComponentState.Present => "已安装",
        GpuComponentState.Missing => "未安装",
        _ => "状态未知",
    };
}
