using LifeForEasy.Core.Hardware;

namespace LifeForEasy.Core.Guides;

/// <summary>一个厂商软件种类的静态描述（官方名称、角色、主/备用渠道、是否可选或旧形态）。</summary>
public sealed record GpuSoftwareDescriptor(
    GpuSoftwareKind Kind,
    GpuVendor Vendor,
    GpuComponentRole Role,
    string DisplayName,
    string OfficialUrl,
    string? SecondaryUrl,
    bool IsOptional,
    bool IsLegacy);

/// <summary>
/// 显卡软件与官方 URL 的唯一静态映射表（内容与调研报告 2.6 / 4.4 表一致）。
/// 规则层只从这里取 URL，避免链接散落在多处。
/// </summary>
public static class GpuSoftwareRuleTable
{
    // ── NVIDIA ──────────────────────────────────────────────
    public const string NvidiaDriverUrl = "https://www.nvidia.cn/geforce/drivers/";
    public const string NvidiaAppUrl = "https://www.nvidia.cn/software/nvidia-app/";
    public const string NvidiaControlPanelUrl = "https://apps.microsoft.com/detail/9nf8h0h7wmlt";

    // ── AMD ────────────────────────────────────────────────
    public const string AmdDriverUrl = "https://www.amd.com/zh-cn/support/download/drivers.html";
    public const string AmdAdrenalinUrl = "https://www.amd.com/zh-cn/products/software/adrenalin.html";
    public const string AmdChipsetUrl = "https://www.amd.com/zh-cn/support/download/chipsets.html";

    // ── Intel ──────────────────────────────────────────────
    public const string IntelDownloadCenterUrl = "https://www.intel.cn/content/www/cn/zh/download-center/home.html";
    public const string IntelDsaUrl = "https://www.intel.cn/content/www/cn/zh/support/detect.html";
    public const string IntelIgsStoreUrl = "https://apps.microsoft.com/detail/9p8k5g2mww6z";
    public const string IntelGccStoreUrl = "https://apps.microsoft.com/detail/9plfnlnt3g5g";
    public const string IntelArcControlUrl = "https://www.intel.com/content/www/us/en/download/727323/739868/";
    public const string IntelArcGraphicsDriverUrl = "https://www.intel.cn/content/www/cn/zh/download/785597/intel-arc-graphics-windows.html";
    public const string IntelLegacyGraphicsDriverUrl = "https://www.intel.cn/content/www/cn/zh/download/864990/intel-11th-14th-gen-processor-graphics-windows.html";

    /// <summary>三家厂商驱动下载主入口（用于驱动 Missing / Fault 提醒）。</summary>
    public static string DriverDownloadUrl(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => NvidiaDriverUrl,
        GpuVendor.Amd => AmdDriverUrl,
        GpuVendor.Intel => IntelDownloadCenterUrl,
        _ => string.Empty,
    };

    /// <summary>驱动下载备用入口（部分厂商没有第二官方入口时返回 null）。</summary>
    public static string? DriverDownloadUrlSecondary(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => NvidiaAppUrl,
        GpuVendor.Amd => AmdAdrenalinUrl,
        GpuVendor.Intel => IntelIgsStoreUrl,
        _ => null,
    };

    /// <summary>获取一个软件种类的静态描述。</summary>
    public static GpuSoftwareDescriptor Get(GpuSoftwareKind kind) => kind switch
    {
        GpuSoftwareKind.NvidiaApp => new(kind, GpuVendor.Nvidia, GpuComponentRole.ManagementApp, "NVIDIA App", NvidiaAppUrl, null, false, false),
        GpuSoftwareKind.NvidiaControlPanel => new(kind, GpuVendor.Nvidia, GpuComponentRole.ControlPanel, "NVIDIA Control Panel", NvidiaControlPanelUrl, null, false, false),
        GpuSoftwareKind.NvidiaGeForceExperience => new(kind, GpuVendor.Nvidia, GpuComponentRole.ManagementApp, "GeForce Experience", NvidiaAppUrl, null, false, true),
        GpuSoftwareKind.AmdAdrenalin => new(kind, GpuVendor.Amd, GpuComponentRole.ControlPanel, "AMD Software: Adrenalin Edition", AmdDriverUrl, AmdAdrenalinUrl, false, false),
        GpuSoftwareKind.AmdCatalystControlCenter => new(kind, GpuVendor.Amd, GpuComponentRole.ControlPanel, "AMD Catalyst Control Center", AmdDriverUrl, null, false, true),
        GpuSoftwareKind.IntelGraphicsSoftware => new(kind, GpuVendor.Intel, GpuComponentRole.ControlPanel, "Intel Graphics Software", IntelDownloadCenterUrl, IntelIgsStoreUrl, false, false),
        GpuSoftwareKind.IntelArcControl => new(kind, GpuVendor.Intel, GpuComponentRole.ControlPanel, "Intel Arc Control", IntelDownloadCenterUrl, IntelArcControlUrl, false, true),
        GpuSoftwareKind.IntelGraphicsCommandCenter => new(kind, GpuVendor.Intel, GpuComponentRole.ControlPanel, "Intel Graphics Command Center", IntelGccStoreUrl, IntelDownloadCenterUrl, false, false),
        GpuSoftwareKind.IntelDriverSupportAssistant => new(kind, GpuVendor.Intel, GpuComponentRole.UpdateAssistant, "Intel Driver & Support Assistant", IntelDsaUrl, null, true, false),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的显卡软件种类"),
    };

    /// <summary>某厂商在诊断组件列表中展示的全部软件种类（顺序即展示顺序）。</summary>
    public static IReadOnlyList<GpuSoftwareKind> KindsForVendor(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia =>
        [
            GpuSoftwareKind.NvidiaApp,
            GpuSoftwareKind.NvidiaControlPanel,
            GpuSoftwareKind.NvidiaGeForceExperience,
        ],
        GpuVendor.Amd =>
        [
            GpuSoftwareKind.AmdAdrenalin,
            GpuSoftwareKind.AmdCatalystControlCenter,
        ],
        GpuVendor.Intel =>
        [
            GpuSoftwareKind.IntelGraphicsSoftware,
            GpuSoftwareKind.IntelArcControl,
            GpuSoftwareKind.IntelGraphicsCommandCenter,
            GpuSoftwareKind.IntelDriverSupportAssistant,
        ],
        _ => [],
    };

    /// <summary>全部软件种类（供测试与审计遍历 URL）。</summary>
    public static IReadOnlyList<GpuSoftwareKind> AllKinds { get; } = Enum.GetValues<GpuSoftwareKind>();
}
