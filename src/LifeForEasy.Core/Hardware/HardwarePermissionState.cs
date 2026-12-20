namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 硬件信息页当前的管理员权限状态。界面按钮、警示条与状态文案统一由该状态驱动，
/// 避免多个布尔标志各自变化导致显示不同步。
/// </summary>
public enum HardwarePermissionState
{
    /// <summary>尚未取得有效报告（或尚未检测），无法判断是否需要管理员权限。</summary>
    Unknown = 0,

    /// <summary>已通过管理员进程重新采集并合并，全部安全状态均已读取，不再需要申请权限。</summary>
    Granted = 1,

    /// <summary>存在因权限不足无法读取的字段，可在当前页面申请管理员权限。</summary>
    Denied = 2,

    /// <summary>普通权限已足够读取全部安全状态，不需要管理员权限。</summary>
    NotRequired = 3,

    /// <summary>
    /// 采集异常（组件/依赖不可用、WMI 查询失败等），无法判断权限是否足够；
    /// 界面应显示异常状态与重试提示，不显示“申请权限”。
    /// </summary>
    Unavailable = 4,
}
