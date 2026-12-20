namespace LifeForEasy.Core.Guides;

/// <summary>单个显示适配器的驱动状态。Unknown 永不降级成 Missing。</summary>
public enum GpuDriverStatus
{
    /// <summary>无法判定（来源失败、证据不足或不认识的错误码）。</summary>
    Unknown = 0,

    /// <summary>厂商驱动已加载且工作正常。</summary>
    Healthy = 1,

    /// <summary>驱动未安装（错误码 28，或 Basic Display 接管且有厂商显示设备佐证）。</summary>
    Missing = 2,

    /// <summary>驱动已安装但异常（31/10/43/12/14 等非 0 错误码）。</summary>
    Fault = 3,

    /// <summary>设备被禁用（错误码 22），不是缺驱动。</summary>
    Disabled = 4,

    /// <summary>虚拟/软件显示适配器、幽灵设备（45）等，不参与告警。</summary>
    NotApplicable = 5,
}

/// <summary>单个厂商组件（控制面板 / 管理软件）的存在性判定。</summary>
public enum GpuComponentState
{
    /// <summary>无法确认（阅读失败或证据不足）。</summary>
    Unknown = 0,

    /// <summary>已安装（至少一个阳性证据）。</summary>
    Present = 1,

    /// <summary>确认缺失（全部适用来源成功读取且均无阳性证据）。</summary>
    Missing = 2,
}

/// <summary>厂商显卡控制面板 / 管理软件种类。URL 映射见 <see cref="GpuSoftwareRuleTable"/>。</summary>
public enum GpuSoftwareKind
{
    NvidiaApp = 1,
    NvidiaControlPanel = 2,

    /// <summary>旧形态，仅兼容识别。</summary>
    NvidiaGeForceExperience = 3,

    /// <summary>AMD Software: Adrenalin Edition / PRO Edition。</summary>
    AmdAdrenalin = 10,

    /// <summary>旧形态，仅兼容识别。</summary>
    AmdCatalystControlCenter = 11,

    /// <summary>Intel Graphics Software，当前形态。</summary>
    IntelGraphicsSoftware = 20,

    /// <summary>旧形态，已被 Intel Graphics Software 取代。</summary>
    IntelArcControl = 21,

    /// <summary>Microsoft Store 分发的旧形态。</summary>
    IntelGraphicsCommandCenter = 22,

    /// <summary>可选的驱动更新助手，不参与缺失告警。</summary>
    IntelDriverSupportAssistant = 23,
}

/// <summary>组件在显卡使用流程中的角色。</summary>
public enum GpuComponentRole
{
    /// <summary>显示驱动（适配器级，不走软件判定）。</summary>
    DisplayDriver = 0,

    /// <summary>图形控制面板。</summary>
    ControlPanel = 1,

    /// <summary>驱动管理/更新与图形设置合一的管理软件。</summary>
    ManagementApp = 2,

    /// <summary>可选的更新助手（如 Intel DSA）。</summary>
    UpdateAssistant = 3,
}

/// <summary>提醒严重级别，数值越大越严重。</summary>
public enum GpuNoticeSeverity
{
    Info = 0,
    Recommendation = 1,
    Warning = 2,
    Critical = 3,
}

/// <summary>提醒种类。</summary>
public enum GpuNoticeKind
{
    DriverMissing = 0,
    DriverFault = 1,
    DriverDisabled = 2,
    SoftwareMissing = 3,

    /// <summary>检测到旧形态软件，建议升级到新形态。</summary>
    SoftwareOutdated = 4,
    DetectionIncomplete = 5,
    NoGpuOrVirtual = 6,
    LicenseNotGranted = 7,

    /// <summary>建议安装可整合旧面板的新管理软件（如仅有 NVIDIA Control Panel 时建议 NVIDIA App）。</summary>
    SoftwareRecommended = 8,
}

/// <summary>诊断证据来源。</summary>
public enum GpuProbeSource
{
    Wmi = 0,
    Registry = 1,
    FileSystem = 2,
    UninstallRegistry = 3,
    AppModelRepository = 4,
    StartMenu = 5,
}

/// <summary>诊断整体可信度。</summary>
public enum GpuDetectionConfidence
{
    None = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

/// <summary>单次来源探测的结果分类。</summary>
public enum GpuProbeOutcome
{
    Success = 0,
    AccessDenied = 1,
    ComponentUnavailable = 2,
    QueryFailed = 3,
    Unknown = 4,
}
