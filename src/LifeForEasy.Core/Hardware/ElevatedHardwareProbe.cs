namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 管理员权限下的只读硬件采集入口。由提权助手进程调用（已提权上下文），
/// 用于读取 TPM / BitLocker 等仅管理员可访问的管理接口，回传统一分组报告。
/// 只读，不写注册表、不写快照、不执行任何外部命令。
/// </summary>
public static class ElevatedHardwareProbe
{
    /// <summary>
    /// 在已提权的助手进程内执行一次硬件探测并转成统一分组报告。
    /// 单项采集失败只影响该字段，不抛异常；只有探测整体不可用时才由调用方兜底。
    /// </summary>
    public static HardwareReport Collect()
    {
        var snapshot = new WindowsHardwareDetector().Detect();
        return HardwareReport.FromSnapshot(snapshot);
    }
}
