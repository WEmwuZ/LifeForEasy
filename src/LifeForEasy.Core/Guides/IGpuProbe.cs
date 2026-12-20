namespace LifeForEasy.Core.Guides;

/// <summary>
/// 只读探测：一次返回原始证据，不做业务判定；任何失败折叠进返回对象，不抛异常。
/// 实现绝不允许写入注册表、启动进程、申请提权或触发安装。
/// </summary>
public interface IGpuProbe
{
    /// <summary>执行一次只读采集。</summary>
    GpuProbeSnapshot Collect();
}

/// <summary>
/// 显卡引导诊断服务。UI 只通过它拿诊断结果；未授予硬件读取许可时不调用探测。
/// </summary>
public interface IGpuGuideDiagnosisProvider
{
    /// <summary>
    /// 执行一次诊断（内部 Task.Run 执行 Collect + Diagnose）。
    /// 失败或未许可返回 IsEvaluated=false 或全 Unknown 的诊断，不抛异常；
    /// 单飞去抖：进行中的调用复用同一个任务。
    /// </summary>
    Task<GpuGuideDiagnosis> DiagnoseAsync(CancellationToken cancellationToken = default);
}
