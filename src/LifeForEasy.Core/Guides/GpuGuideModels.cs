using LifeForEasy.Core.Hardware;

namespace LifeForEasy.Core.Guides;

/// <summary>单个显示适配器的驱动诊断。来自 WMI 或注册表兜底。</summary>
public sealed record GpuAdapterDiagnosis(
    string Name,
    GpuVendor Vendor,
    string? PnpDeviceId,
    string? DriverVersion,
    string? DriverDate,
    GpuDriverStatus Status,
    int? ConfigManagerErrorCode,
    string? StatusText,
    string Reason,
    bool IsIntegrated,
    bool IsVirtual,
    GpuProbeSource Source,
    string? MatchedRegistryKey,
    IReadOnlyList<string> FailedSources)
{
    /// <summary>是否为三家可提供引导的厂商。</summary>
    public bool HasVendorGuide => Vendor is GpuVendor.Nvidia or GpuVendor.Amd or GpuVendor.Intel;

    /// <summary>是否有可展示的驱动版本。</summary>
    public bool HasDriverVersion => !string.IsNullOrWhiteSpace(DriverVersion);
}

/// <summary>单个厂商软件的检查结果。</summary>
public sealed record GpuComponentCheck(
    GpuSoftwareKind Kind,
    GpuVendor Vendor,
    GpuComponentRole Role,
    string DisplayName,
    GpuComponentState State,
    string? InstalledVersion,
    GpuProbeSource? StrongestEvidence,
    IReadOnlyList<GpuProbeSource> Evidence,
    IReadOnlyList<GpuProbeSource> FailedSources,
    string OfficialUrl,
    string? SecondaryUrl = null,
    bool IsOptional = false,
    bool IsLegacy = false)
{
    /// <summary>是否可提供官方下载渠道。</summary>
    public bool HasOfficialUrl => !string.IsNullOrWhiteSpace(OfficialUrl);
}

/// <summary>一条面向用户的提醒。</summary>
public sealed record GpuNotice(
    GpuNoticeKind Kind,
    GpuNoticeSeverity Severity,
    GpuVendor? Vendor,
    GpuSoftwareKind? SoftwareKind,
    string Title,
    string Detail,
    string? OfficialUrl,
    string? SecondaryUrl = null)
{
    /// <summary>是否带有官方链接。</summary>
    public bool HasOfficialUrl => !string.IsNullOrWhiteSpace(OfficialUrl);

    /// <summary>是否带有第二官方链接。</summary>
    public bool HasSecondaryUrl => !string.IsNullOrWhiteSpace(SecondaryUrl);
}

/// <summary>整机显卡引导诊断结果，由 <see cref="GpuGuideDiagnoser.Diagnose"/> 产生。</summary>
public sealed record GpuGuideDiagnosis(
    IReadOnlyList<GpuAdapterDiagnosis> Adapters,
    IReadOnlyList<GpuComponentCheck> Components,
    IReadOnlyList<GpuNotice> Notices,
    GpuVendor[] RelevantVendors,
    bool IsEvaluated,
    GpuDetectionConfidence Confidence,
    string? IncompleteReason,
    DateTimeOffset CapturedAt)
{
    /// <summary>未评估（未许可）时的空结果。</summary>
    public static GpuGuideDiagnosis NotEvaluated(DateTimeOffset capturedAt)
        => new(
            [],
            [],
            [
                new GpuNotice(
                    GpuNoticeKind.LicenseNotGranted,
                    GpuNoticeSeverity.Info,
                    null,
                    null,
                    "未开启硬件信息读取许可",
                    "当前未允许读取硬件信息，无法检测驱动与显卡控制面板。请在“设置”中允许读取硬件信息后再检测；下方仍会展示已识别厂商的静态引导内容。",
                    null),
            ],
            [],
            false,
            GpuDetectionConfidence.None,
            "未开启硬件信息读取许可",
            capturedAt);

    /// <summary>是否存在需要用户处理的驱动类问题（Warning / Critical）。</summary>
    public bool HasDriverProblem => Notices.Any(n => n.Severity >= GpuNoticeSeverity.Warning
        && n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.DriverFault or GpuNoticeKind.DriverDisabled);

    /// <summary>是否存在需要处理的软件类告警（仅当驱动类没有更高优先级告警时才会产出）。</summary>
    public bool HasSoftwareWarning => Notices.Any(n => n.Kind == GpuNoticeKind.SoftwareMissing
        && n.Severity >= GpuNoticeSeverity.Warning);

    /// <summary>是否完全正常（已评估、无 Warning/Critical 提醒）。</summary>
    public bool IsAllHealthy => IsEvaluated && Notices.All(n => n.Severity < GpuNoticeSeverity.Warning);
}

/// <summary>一次只读探测收集到的原始证据快照（纯数据，供规则单测注入）。</summary>
public sealed record GpuProbeSnapshot(
    IReadOnlyList<RawDisplayAdapter> WmiAdapters,
    IReadOnlyList<RawPnpDevice> UninstalledPnpDevices,
    IReadOnlyList<RawRegistryAdapter> RegistryAdapters,
    GpuProbeOutcome WmiOutcome,
    GpuProbeOutcome RegistryOutcome,
    IReadOnlyList<InstalledSoftwareEntry> UninstallEntries,
    IReadOnlyList<string> ExistingPaths,
    IReadOnlyList<string> StartMenuShortcutNames,
    IReadOnlyList<string> AppxPackageFamilies,
    IReadOnlyList<string> PackageRootFolders,
    IReadOnlyList<GpuProbeSource> FailedSources)
{
    /// <summary>空快照：所有来源查询成功但没有任何证据。</summary>
    public static GpuProbeSnapshot Empty { get; } = new(
        [],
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
}

/// <summary>WMI Win32_VideoController 的原始字段。</summary>
public sealed record RawDisplayAdapter(
    string? Name,
    string? PnpDeviceId,
    string? DriverVersion,
    string? DriverDate,
    int? ConfigManagerErrorCode,
    string? Status,
    int? Availability,
    string? InstalledDisplayDrivers,
    string? InfFilename);

/// <summary>WMI Win32_PnPEntity 中未安装驱动的设备（主要用于 Basic Display 的厂商佐证）。</summary>
public sealed record RawPnpDevice(
    string? Name,
    string? PnpDeviceId,
    int? ConfigManagerErrorCode,
    string? Status);

/// <summary>注册表 Display Class 实例键（四位数字子键）的原始值。</summary>
public sealed record RawRegistryAdapter(
    string SubKeyName,
    string? DriverDesc,
    string? ProviderName,
    string? DriverVersion,
    string? DriverDate,
    string? InfPath,
    string? InfSection,
    string? MatchingDeviceId,
    string? ReleaseVersion,
    bool DriverFilesPresent = true);

/// <summary>卸载键中的一条已安装软件登记。</summary>
public sealed record InstalledSoftwareEntry(
    string? DisplayName,
    string? Publisher,
    string? DisplayVersion,
    string? InstallLocation,
    GpuProbeSource Source);
