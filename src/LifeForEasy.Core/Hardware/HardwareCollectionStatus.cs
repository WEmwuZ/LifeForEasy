using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;

namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 硬件采集（尤其是安全状态读取）的明确状态码。
///
/// 设计目的：把“权限不足”“采集组件/依赖缺失”“WMI 查询失败”“未检测到设备”“未知/其它失败”
/// 区分开，界面与日志不再依赖底层异常文本判断状态；单个字段失败只影响该字段。
/// </summary>
public enum HardwareCollectionStatus
{
    /// <summary>尚未采集、无有效值或无法判断。</summary>
    Unknown = 0,

    /// <summary>采集成功并取得有效值。</summary>
    Success = 1,

    /// <summary>接口存在但当前权限被拒绝（可申请管理员权限后重试）。</summary>
    PermissionDenied = 2,

    /// <summary>采集所依赖的程序集/类型/组件缺失或无法加载（如 System.Management 加载失败）。</summary>
    ComponentUnavailable = 3,

    /// <summary>WMI 命名空间不可用、查询失败或 COM/底层读取失败。</summary>
    QueryFailed = 4,

    /// <summary>查询成功但没有检测到对应设备（如未检测到 TPM）。</summary>
    NotFound = 5,

    /// <summary>其它未分类的采集失败。</summary>
    Failed = 6,
}

/// <summary>
/// 硬件信息页的整体采集状态（由权限状态、检测忙碌状态与字段状态派生）。
/// 与逐字段的 <see cref="HardwareCollectionStatus"/> 互补：字段状态表达单项失败类型，
/// 页面状态表达整页当前应展示的主状态。
/// </summary>
public enum HardwareCollectionState
{
    /// <summary>尚未检测或没有报告。</summary>
    Unknown = 0,

    /// <summary>正在检测。</summary>
    Collecting = 1,

    /// <summary>采集正常。</summary>
    Normal = 2,

    /// <summary>存在权限不足字段，需要申请管理员权限。</summary>
    PermissionRequired = 3,

    /// <summary>采集组件/依赖不可用（缺少必要组件或安装不完整）。</summary>
    ComponentUnavailable = 4,

    /// <summary>部分或全部 WMI 查询失败。</summary>
    QueryFailed = 5,

    /// <summary>其它采集失败。</summary>
    Failed = 6,

    /// <summary>已通过管理员权限重新采集，但仍有字段因权限或系统限制未能读取。</summary>
    PermissionRestricted = 7,
}

/// <summary>状态码的纯函数辅助：异常分类、文本推断、字段展示文本与安全读取包装。</summary>
public static class HardwareCollectionStatusRules
{
    /// <summary>是否属于“程序集/类型加载失败”类异常（包含 InnerException 展开）。</summary>
    public static bool IsComponentLoadFailure(Exception? exception)
    {
        if (exception is null)
        {
            return false;
        }

        if (exception is FileNotFoundException
            or FileLoadException
            or BadImageFormatException
            or TypeLoadException
            or ReflectionTypeLoadException
            or MissingMethodException
            or MissingFieldException
            or MissingMemberException
            or DllNotFoundException
            or EntryPointNotFoundException
            or TypeInitializationException)
        {
            return true;
        }

        if (exception is AggregateException aggregate)
        {
            return aggregate.InnerExceptions.Any(IsComponentLoadFailure);
        }

        return exception.InnerException is not null && IsComponentLoadFailure(exception.InnerException);
    }

    /// <summary>
    /// 把底层异常归类为状态码。此方法不会在编译/JIT 期直接引用 System.Management 类型，
    /// 因此即使该程序集缺失也可以安全调用（用于外层 JIT/加载失败的兜底归类）。
    /// </summary>
    public static HardwareCollectionStatus ClassifyException(Exception? exception)
    {
        if (exception is null)
        {
            return HardwareCollectionStatus.Unknown;
        }

        if (IsComponentLoadFailure(exception))
        {
            // 组件加载失败优先于其内部可能包裹的其它异常。
            return HardwareCollectionStatus.ComponentUnavailable;
        }

        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                var innerStatus = ClassifyException(inner);
                if (innerStatus is not (HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Failed))
                {
                    return innerStatus;
                }
            }
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is UnauthorizedAccessException or SecurityException)
            {
                return HardwareCollectionStatus.PermissionDenied;
            }

            // ManagementException 通过反射读取 ErrorCode，避免本方法直接依赖 System.Management。
            if (string.Equals(
                    current.GetType().FullName,
                    "System.Management.ManagementException",
                    StringComparison.Ordinal))
            {
                return IsManagementAccessDenied(current)
                    ? HardwareCollectionStatus.PermissionDenied
                    : HardwareCollectionStatus.QueryFailed;
            }

            if (current is TimeoutException
                or InvalidOperationException
                or IOException
                or NotSupportedException
                or COMException)
            {
                return HardwareCollectionStatus.QueryFailed;
            }

            // 注意：这里不能直接引用 System.Management 的异常类型，否则在程序集缺失时
            // 本方法的 JIT 也会失败；其它 System.Management 异常由其基类
            // (InvalidOperationException / ManagementException) 覆盖。
        }

        return HardwareCollectionStatus.Failed;
    }

    /// <summary>从字段展示文本推断状态（兼容旧快照/旧载荷未带状态码的字段）。</summary>
    public static HardwareCollectionStatus InferFromValue(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || string.Equals(text, SecurityInfo.Unknown, StringComparison.Ordinal))
        {
            return HardwareCollectionStatus.Unknown;
        }

        if (string.Equals(text, SecurityInfo.PermissionDenied, StringComparison.Ordinal))
        {
            return HardwareCollectionStatus.PermissionDenied;
        }

        if (string.Equals(text, SecurityInfo.ComponentUnavailable, StringComparison.Ordinal))
        {
            return HardwareCollectionStatus.ComponentUnavailable;
        }

        if (string.Equals(text, SecurityInfo.QueryFailed, StringComparison.Ordinal))
        {
            return HardwareCollectionStatus.QueryFailed;
        }

        if (string.Equals(text, SecurityInfo.CollectionFailed, StringComparison.Ordinal))
        {
            return HardwareCollectionStatus.Failed;
        }

        if (text.StartsWith(SecurityInfo.NotFound, StringComparison.Ordinal))
        {
            return HardwareCollectionStatus.NotFound;
        }

        return HardwareCollectionStatus.Success;
    }

    /// <summary>状态对应的字段展示文本（不含任何底层异常消息）。</summary>
    public static string ToFieldText(HardwareCollectionStatus status) => status switch
    {
        HardwareCollectionStatus.PermissionDenied => SecurityInfo.PermissionDenied,
        HardwareCollectionStatus.ComponentUnavailable => SecurityInfo.ComponentUnavailable,
        HardwareCollectionStatus.QueryFailed => SecurityInfo.QueryFailed,
        HardwareCollectionStatus.Failed => SecurityInfo.CollectionFailed,
        HardwareCollectionStatus.NotFound => SecurityInfo.NotFound,
        _ => SecurityInfo.Unknown,
    };

    /// <summary>状态是否属于“采集失败/异常”类（不是正常的业务状态）。</summary>
    public static bool IsFailure(HardwareCollectionStatus status)
        => status is HardwareCollectionStatus.ComponentUnavailable
            or HardwareCollectionStatus.QueryFailed
            or HardwareCollectionStatus.Failed;

    /// <summary>把单个字段/采集失败状态映射为页面级采集状态。</summary>
    public static HardwareCollectionState ToCollectionState(HardwareCollectionStatus status) => status switch
    {
        HardwareCollectionStatus.PermissionDenied => HardwareCollectionState.PermissionRequired,
        HardwareCollectionStatus.ComponentUnavailable => HardwareCollectionState.ComponentUnavailable,
        HardwareCollectionStatus.QueryFailed => HardwareCollectionState.QueryFailed,
        HardwareCollectionStatus.Failed => HardwareCollectionState.Failed,
        HardwareCollectionStatus.Success => HardwareCollectionState.Normal,
        _ => HardwareCollectionState.Unknown,
    };

    /// <summary>解析传输载荷中的状态字符串；无法解析时返回 Unknown。</summary>
    public static HardwareCollectionStatus Parse(string? statusText)
        => Enum.TryParse<HardwareCollectionStatus>(statusText, ignoreCase: true, out var status)
           && Enum.IsDefined(status)
            ? status
            : HardwareCollectionStatus.Unknown;

    /// <summary>
    /// 安全读取包装：执行一项字段采集并把任何异常转为状态码；
    /// 单项失败不会影响其它字段，也不会把 ex.Message 写入返回值。
    /// </summary>
    public static (T Value, HardwareCollectionStatus Status) SafeRead<T>(
        Func<T> read,
        T fallback,
        string? diagnosticName = null)
    {
        try
        {
            return (read(), HardwareCollectionStatus.Success);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] {diagnosticName ?? "read"} failed: {ex}");
            var status = ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.Failed;
            }

            return (fallback, status);
        }
    }

    /// <summary>
    /// 汇总报告中最严重的“采集异常”状态（不含权限不足）：
    /// 组件不可用 &gt; 查询失败 &gt; 采集失败。
    /// </summary>
    public static HardwareCollectionStatus FindFailureStatus(HardwareReport? report)
    {
        if (report is null)
        {
            return HardwareCollectionStatus.Unknown;
        }

        var found = HardwareCollectionStatus.Unknown;
        foreach (var group in report.Groups)
        {
            foreach (var field in group.Fields)
            {
                var status = field.Status == HardwareCollectionStatus.Unknown
                    ? InferFromValue(field.Value)
                    : field.Status;
                if (!IsFailure(status))
                {
                    continue;
                }

                if (found == HardwareCollectionStatus.Unknown || FailurePriority(status) < FailurePriority(found))
                {
                    found = status;
                }
            }
        }

        return found;
    }

    /// <summary>
    /// 汇总整份报告的状态：异常优先，其次权限不足，再次是否取得有效数据。
    /// </summary>
    public static HardwareCollectionStatus Summarize(HardwareReport? report)
    {
        if (report is null)
        {
            return HardwareCollectionStatus.Unknown;
        }

        var failure = FindFailureStatus(report);
        if (failure != HardwareCollectionStatus.Unknown)
        {
            return failure;
        }

        if (report.HasPermissionDenied)
        {
            return HardwareCollectionStatus.PermissionDenied;
        }

        foreach (var group in report.Groups)
        {
            foreach (var field in group.Fields)
            {
                var status = field.Status == HardwareCollectionStatus.Unknown
                    ? InferFromValue(field.Value)
                    : field.Status;
                if (status is HardwareCollectionStatus.Success or HardwareCollectionStatus.NotFound)
                {
                    return HardwareCollectionStatus.Success;
                }
            }
        }

        return HardwareCollectionStatus.Unknown;
    }

    /// <summary>由报告与授权结果推导界面权限状态（保持授予成功后不再呈现“需要授权”）。</summary>
    public static HardwarePermissionState DeterminePermissionState(HardwareReport? report, bool adminGranted)
    {
        if (report is null)
        {
            return HardwarePermissionState.Unknown;
        }

        if (adminGranted)
        {
            return HardwarePermissionState.Granted;
        }

        if (FindFailureStatus(report) != HardwareCollectionStatus.Unknown)
        {
            // 采集组件缺失/查询失败时无法判断是否需要管理员权限，也不应显示“申请权限”。
            return HardwarePermissionState.Unavailable;
        }

        if (report.HasPermissionDenied)
        {
            return HardwarePermissionState.Denied;
        }

        // 报告分组齐全但没有任何有效字段：尚未完成检测或探测不可用，保持 Unknown，
        // 不能误判为“普通权限已足够读取全部安全状态”。
        if (report.Groups.Count == 0 || report.Groups.All(g => !g.HasData))
        {
            return HardwarePermissionState.Unknown;
        }

        return HardwarePermissionState.NotRequired;
    }

    /// <summary>由报告与授权结果推导采集状态（异常优先于权限不足）。</summary>
    public static HardwareCollectionState DetermineCollectionState(
        HardwareReport? report,
        bool adminGranted,
        bool isDetecting = false)
    {
        if (isDetecting && report is null)
        {
            return HardwareCollectionState.Collecting;
        }

        if (report is null)
        {
            return HardwareCollectionState.Unknown;
        }

        var failure = FindFailureStatus(report);
        if (failure != HardwareCollectionStatus.Unknown)
        {
            return failure switch
            {
                HardwareCollectionStatus.ComponentUnavailable => HardwareCollectionState.ComponentUnavailable,
                HardwareCollectionStatus.QueryFailed => HardwareCollectionState.QueryFailed,
                _ => HardwareCollectionState.Failed,
            };
        }

        if (report.HasPermissionDenied)
        {
            return adminGranted
                ? HardwareCollectionState.PermissionRestricted
                : HardwareCollectionState.PermissionRequired;
        }

        if (report.Groups.Count == 0 || report.Groups.All(g => !g.HasData))
        {
            return HardwareCollectionState.Unknown;
        }

        return HardwareCollectionState.Normal;
    }

    private static int FailurePriority(HardwareCollectionStatus status) => status switch
    {
        HardwareCollectionStatus.ComponentUnavailable => 0,
        HardwareCollectionStatus.QueryFailed => 1,
        HardwareCollectionStatus.Failed => 2,
        _ => int.MaxValue,
    };

    private static bool IsManagementAccessDenied(Exception managementException)
    {
        try
        {
            var property = managementException.GetType().GetProperty("ErrorCode", BindingFlags.Public | BindingFlags.Instance);
            var code = property?.GetValue(managementException)?.ToString();
            return string.Equals(code, "AccessDenied", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(code, "PrivilegeNotHeld", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is TargetInvocationException or MissingMemberException or NotSupportedException)
        {
            return false;
        }
    }
}
