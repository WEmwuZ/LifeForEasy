namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 安全与虚拟化状态。全部字段都是文本：
///   - 状态类字段取值：“已启用 / 已关闭 / 权限不足 / 组件不可用 / 查询失败 / 采集失败 / 未知”；
///   - 版本类字段取具体版本号，读不到时同样按状态文本区分。
///
/// “权限不足”专指查询接口存在但当前进程权限不够（管理接口返回 AccessDenied）；
/// “组件不可用”指采集依赖的程序集/类型加载失败（例如 System.Management 加载失败）；
/// “查询失败”指 WMI 查询、COM 调用或命名空间不可用等底层读取失败；
/// “采集失败”指其它未分类异常导致采集不可用；
/// “未检测到…”指查询成功但没有对应设备；
/// “未知”指尚未采集、返回空值或无法判断。
/// </summary>
/// <param name="SecureBoot">安全启动状态（注册表，普通权限可读）。</param>
/// <param name="TpmVersion">TPM 规范版本，例如 2.0。</param>
/// <param name="TpmState">TPM 状态，例如“已启用、已激活、已拥有”。</param>
/// <param name="DeviceEncryption">BitLocker / 设备加密状态。</param>
/// <param name="HyperV">Hyper-V（或虚拟化监控程序）是否正在运行。</param>
/// <param name="CpuVirtualization">CPU 虚拟化（VT-x / SVM）是否在固件中启用。</param>
/// <param name="VirtualizationBasedSecurity">基于虚拟化的安全性（VBS）状态。</param>
public sealed record SecurityInfo(
    string SecureBoot,
    string TpmVersion,
    string TpmState,
    string DeviceEncryption,
    string HyperV,
    string CpuVirtualization,
    string VirtualizationBasedSecurity)
{
    /// <summary>安全启动字段的采集状态码。</summary>
    public HardwareCollectionStatus SecureBootStatus { get; init; } = HardwareCollectionStatus.Unknown;

    /// <summary>TPM 版本字段的采集状态码。</summary>
    public HardwareCollectionStatus TpmVersionStatus { get; init; } = HardwareCollectionStatus.Unknown;

    /// <summary>TPM 状态字段的采集状态码。</summary>
    public HardwareCollectionStatus TpmStateStatus { get; init; } = HardwareCollectionStatus.Unknown;

    /// <summary>设备加密 / BitLocker 字段的采集状态码。</summary>
    public HardwareCollectionStatus DeviceEncryptionStatus { get; init; } = HardwareCollectionStatus.Unknown;

    /// <summary>Hyper-V 字段的采集状态码。</summary>
    public HardwareCollectionStatus HyperVStatus { get; init; } = HardwareCollectionStatus.Unknown;

    /// <summary>CPU 虚拟化字段的采集状态码。</summary>
    public HardwareCollectionStatus CpuVirtualizationStatus { get; init; } = HardwareCollectionStatus.Unknown;

    /// <summary>VBS 字段的采集状态码。</summary>
    public HardwareCollectionStatus VirtualizationBasedSecurityStatus { get; init; } = HardwareCollectionStatus.Unknown;

    /// <summary>状态文本常量：已启用。</summary>
    public const string Enabled = "已启用";

    /// <summary>状态文本常量：已关闭。</summary>
    public const string Disabled = "已关闭";

    /// <summary>状态文本常量：未知。</summary>
    public const string Unknown = "未知";

    /// <summary>状态文本常量：权限不足（接口存在但当前权限被拒绝）。</summary>
    public const string PermissionDenied = "权限不足";

    /// <summary>状态文本常量：采集组件/依赖不可用（程序集或类型加载失败）。</summary>
    public const string ComponentUnavailable = "组件不可用";

    /// <summary>状态文本常量：WMI 查询/命名空间/COM 读取失败。</summary>
    public const string QueryFailed = "查询失败";

    /// <summary>状态文本常量：其它未分类的采集失败。</summary>
    public const string CollectionFailed = "采集失败";

    /// <summary>状态文本前缀：查询成功但未检测到设备（例如“未检测到 TPM”）。</summary>
    public const string NotFound = "未检测到";

    /// <summary>该组是否包含任何“权限不足”字段（用于决定是否显示申请权限按钮）。</summary>
    public bool HasPermissionDenied
        => IsDenied(SecureBoot, SecureBootStatus)
           || IsDenied(TpmVersion, TpmVersionStatus)
           || IsDenied(TpmState, TpmStateStatus)
           || IsDenied(DeviceEncryption, DeviceEncryptionStatus)
           || IsDenied(HyperV, HyperVStatus)
           || IsDenied(CpuVirtualization, CpuVirtualizationStatus)
           || IsDenied(VirtualizationBasedSecurity, VirtualizationBasedSecurityStatus);

    /// <summary>空/未知占位：全部为“未知”。</summary>
    public static SecurityInfo UnknownAll { get; } = new(
        Unknown, Unknown, Unknown, Unknown, Unknown, Unknown, Unknown);

    private static bool IsDenied(string value, HardwareCollectionStatus status)
        => status == HardwareCollectionStatus.PermissionDenied
           || string.Equals(value, PermissionDenied, StringComparison.Ordinal);
}
