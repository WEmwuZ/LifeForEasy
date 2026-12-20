namespace LifeForEasy.Core.Hardware;

/// <summary>硬件信息页首次管理员许可流程的阶段。</summary>
public enum HardwareFirstLoadPhase
{
    /// <summary>尚未处理首次管理员许可：先弹出许可弹窗，不启动普通权限探测。</summary>
    NeedsPrompt = 0,

    /// <summary>用户已允许：正在申请管理员权限 / 等待管理员只读采集结果。</summary>
    RequestAdmin = 1,

    /// <summary>管理员只读采集成功：已直接使用管理员结果展示。</summary>
    AdminCompleted = 2,

    /// <summary>有限模式：用户不允许、关闭弹窗或 UAC 未通过，仅以普通权限读取，并提示进阶内容需要管理员权限。</summary>
    Limited = 3,

    /// <summary>首次许可已处理过：按原有行为加载时自动普通探测。</summary>
    Normal = 4,
}

/// <summary>首次管理员许可流程的提示文案键（文案由 <see cref="HardwareFirstLoadMessages"/> 提供）。</summary>
public static class HardwareFirstLoadTextKeys
{
    /// <summary>正在等待 UAC / 管理员只读采集。</summary>
    public const string AdminRequesting = "Hardware.FirstLoad.AdminRequesting";

    /// <summary>管理员权限下直接采集成功。</summary>
    public const string AdminSucceeded = "Hardware.FirstLoad.AdminSucceeded";

    /// <summary>用户不允许或关闭首次许可弹窗，进入有限模式。</summary>
    public const string LimitedMode = "Hardware.FirstLoad.LimitedMode";

    /// <summary>UAC 被取消或提权失败，退回有限模式。</summary>
    public const string AdminFailedLimited = "Hardware.FirstLoad.AdminFailedLimited";
}

/// <summary>首次管理员许可流程相关的界面文案（简体中文）。</summary>
public static class HardwareFirstLoadMessages
{
    /// <summary>有限模式提示条标题。</summary>
    public const string LimitedModeTitle = "当前为有限模式";

    /// <summary>用户不允许时界面突出展示的完整提示。</summary>
    public const string LimitedModeHint =
        "当前为有限模式：仅展示普通权限可读取的硬件信息；TPM、BitLocker、VBS 等进阶内容需要管理员权限，可点击『申请权限』授权。";

    /// <summary>UAC 被取消或提权失败时退回有限模式的提示。</summary>
    public const string AdminFailedLimited =
        "未取得管理员权限或管理员采集失败，当前为有限模式：仅展示普通权限可读取的硬件信息；TPM、BitLocker、VBS 等进阶内容需要管理员权限，可点击『申请权限』授权。";

    /// <summary>正在等待 UAC 与管理员采集完成。</summary>
    public const string AdminRequesting = "正在申请管理员权限，请在系统弹窗中确认…";

    /// <summary>管理员权限下直接读取成功。</summary>
    public const string AdminSucceeded = "已获得管理员权限，硬件信息已以管理员权限直接读取并刷新。";

    /// <summary>按文案键取提示文案；未知键返回 null。</summary>
    public static string? ForKey(string? key) => key switch
    {
        HardwareFirstLoadTextKeys.AdminRequesting => AdminRequesting,
        HardwareFirstLoadTextKeys.AdminSucceeded => AdminSucceeded,
        HardwareFirstLoadTextKeys.LimitedMode => LimitedModeHint,
        HardwareFirstLoadTextKeys.AdminFailedLimited => AdminFailedLimited,
        _ => null,
    };
}

/// <summary>
/// 硬件信息页首次管理员许可流程状态机（纯逻辑，不依赖 UI 与偏好实现）。
///
/// 约定：
///   - 初始：已允许读取硬件信息且首次许可弹窗尚未处理 → <see cref="HardwareFirstLoadPhase.NeedsPrompt"/>；
///     已处理过，或硬件信息许可未开启 → <see cref="HardwareFirstLoadPhase.Normal"/>；
///   - 允许 → <see cref="HardwareFirstLoadPhase.RequestAdmin"/>（直接走 UAC 管理员只读采集）；
///     管理员采集成功 → <see cref="HardwareFirstLoadPhase.AdminCompleted"/>；
///   - 不允许 / 关闭弹窗 → <see cref="HardwareFirstLoadPhase.Limited"/>；
///   - UAC 取消或提权失败 → <see cref="HardwareFirstLoadPhase.Limited"/>；
///   - 已处理过 → <see cref="HardwareFirstLoadPhase.Normal"/>（保持现状自动普通探测）。
///
/// 非法的转移返回 false 且状态不变，便于重复触发时安全忽略。
/// </summary>
public sealed class HardwareFirstLoadFlow
{
    public HardwareFirstLoadFlow(bool isHardwareInfoAllowed, bool isAdminPromptHandled)
    {
        PromptHandled = isAdminPromptHandled;
        Phase = ResolveInitial(isHardwareInfoAllowed, isAdminPromptHandled);
    }

    /// <summary>当前阶段。</summary>
    public HardwareFirstLoadPhase Phase { get; private set; }

    /// <summary>首次管理员许可弹窗是否已处理（本次流程内或来自持久化偏好）。</summary>
    public bool PromptHandled { get; private set; }

    /// <summary>最近一次有效转移对应的提示文案键；初始状态或常规刷新为 null。</summary>
    public string? LastStatusKey { get; private set; }

    /// <summary>是否尚未处理首次管理员许可：应先弹窗，不启动普通探测。</summary>
    public bool IsPromptPending => Phase == HardwareFirstLoadPhase.NeedsPrompt;

    /// <summary>是否处于有限模式。</summary>
    public bool IsLimited => Phase == HardwareFirstLoadPhase.Limited;

    /// <summary>
    /// 计算初始阶段：未允许读取硬件信息时不弹管理员许可（保持 Normal，由调用方按未许可处理）；
    /// 已允许且未处理首次弹窗时进入 NeedsPrompt；已处理过则为 Normal。
    /// </summary>
    public static HardwareFirstLoadPhase ResolveInitial(bool isHardwareInfoAllowed, bool isAdminPromptHandled)
    {
        if (!isHardwareInfoAllowed)
        {
            return HardwareFirstLoadPhase.Normal;
        }

        return isAdminPromptHandled
            ? HardwareFirstLoadPhase.Normal
            : HardwareFirstLoadPhase.NeedsPrompt;
    }

    /// <summary>
    /// 用户点「允许」：进入管理员权限申请阶段，并标记首次弹窗已处理。
    /// 仅允许从 <see cref="HardwareFirstLoadPhase.NeedsPrompt"/> 转移。
    /// </summary>
    public bool Allow()
    {
        if (Phase != HardwareFirstLoadPhase.NeedsPrompt)
        {
            return false;
        }

        Phase = HardwareFirstLoadPhase.RequestAdmin;
        PromptHandled = true;
        LastStatusKey = HardwareFirstLoadTextKeys.AdminRequesting;
        return true;
    }

    /// <summary>
    /// 用户点「不允许」或关闭弹窗：标记已处理，进入有限模式（普通权限读取）。
    /// 仅允许从 <see cref="HardwareFirstLoadPhase.NeedsPrompt"/> 转移。
    /// </summary>
    public bool Deny()
    {
        if (Phase != HardwareFirstLoadPhase.NeedsPrompt)
        {
            return false;
        }

        Phase = HardwareFirstLoadPhase.Limited;
        PromptHandled = true;
        LastStatusKey = HardwareFirstLoadTextKeys.LimitedMode;
        return true;
    }

    /// <summary>
    /// 管理员只读采集成功：从 RequestAdmin 进入 AdminCompleted。
    /// </summary>
    public bool AdminSucceeded()
    {
        if (Phase != HardwareFirstLoadPhase.RequestAdmin)
        {
            return false;
        }

        Phase = HardwareFirstLoadPhase.AdminCompleted;
        LastStatusKey = HardwareFirstLoadTextKeys.AdminSucceeded;
        return true;
    }

    /// <summary>
    /// UAC 被取消、提权失败或无有效管理员报告：从 RequestAdmin 退回有限模式。
    /// </summary>
    public bool AdminFailedOrCancelled()
    {
        if (Phase != HardwareFirstLoadPhase.RequestAdmin)
        {
            return false;
        }

        Phase = HardwareFirstLoadPhase.Limited;
        LastStatusKey = HardwareFirstLoadTextKeys.AdminFailedLimited;
        return true;
    }

    /// <summary>
    /// 后续通过“申请权限”按钮获得管理员权限并采集成功：结束有限模式，标记管理员已完成。
    /// 可从 RequestAdmin / Limited / Normal 转移；NeedsPrompt 必须先经 Allow 或 Deny。
    /// </summary>
    public bool MarkAdminGranted()
    {
        if (Phase is HardwareFirstLoadPhase.RequestAdmin
            or HardwareFirstLoadPhase.Limited
            or HardwareFirstLoadPhase.Normal)
        {
            Phase = HardwareFirstLoadPhase.AdminCompleted;
            LastStatusKey = HardwareFirstLoadTextKeys.AdminSucceeded;
            return true;
        }

        return false;
    }
}
