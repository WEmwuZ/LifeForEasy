using LifeForEasy.Core.Guides;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 显卡引导诊断服务注册：未授予硬件信息读取许可时绝不触发 WMI/注册表探测。
/// 由 <see cref="AppServices"/> 延迟创建（属性初始化器不在此处读 AppServices.Current）。
/// </summary>
public static class GpuGuideDiagnosisFactory
{
    /// <summary>创建使用真实只读探测器的诊断服务。</summary>
    public static IGpuGuideDiagnosisProvider Create(Func<bool> isAllowed)
        => new GpuGuideDiagnosisProvider(new WindowsGpuProbe(), isAllowed);
}
