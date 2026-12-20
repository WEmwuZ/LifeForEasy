using System.Diagnostics;

namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 把一次探测快照整理成统一分组报告。探测本身仍由注入的
/// <see cref="IHardwareDetector"/> 完成（通常是许可门控后的探测器），
/// 这里只负责把快照映射成 system / processor / board / memory / display /
/// security 同级分组。
///
/// 每次成功探测（结果含至少一个显卡）后，通过可选回调把快照交给共享硬件缓存，
/// 供显卡引导等模块复用，避免重复读取显卡。原有单参数构造保持兼容。
/// </summary>
public sealed class SnapshotHardwareInfoProvider : IHardwareInfoProvider
{
    private readonly IHardwareDetector _detector;
    private readonly Action<HardwareSnapshot>? _onSnapshot;

    public SnapshotHardwareInfoProvider(IHardwareDetector detector, Action<HardwareSnapshot>? onSnapshot = null)
    {
        _detector = detector ?? throw new ArgumentNullException(nameof(detector));
        _onSnapshot = onSnapshot;
    }

    /// <summary>
    /// 执行探测并返回分组报告。探测抛任何异常（含程序集/类型加载失败、权限不足、WMI 失败等）时，
    /// 返回带明确状态码的失败报告，不把底层异常消息暴露给页面，也不让整页失败。
    /// </summary>
    public HardwareReport GetReport()
    {
        try
        {
            var snapshot = _detector.Detect();
            NotifySnapshot(snapshot);
            return HardwareReport.FromSnapshot(snapshot);
        }
        catch (Exception ex)
        {
            // 不限定异常类型：System.Management 加载失败时可能抛 FileNotFoundException、
            // FileLoadException、BadImageFormatException、TypeLoadException、MissingMethodException，
            // 也可能包装在 TypeInitializationException / ReflectionTypeLoadException / AggregateException 中。
            // 全部按状态码降级，异常详情只写调试日志，不进入报告文本。
            Debug.WriteLine($"[Hardware] GetReport 失败（已降级为状态码报告）：{ex}");
            var status = HardwareCollectionStatusRules.ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.Failed;
            }

            return HardwareReport.CreateFailure(status);
        }
    }

    /// <summary>
    /// 探测成功后把含显卡的快照交给缓存回调。回调异常只写调试日志，
    /// 不影响报告返回与既有行为。
    /// </summary>
    private void NotifySnapshot(HardwareSnapshot snapshot)
    {
        if (_onSnapshot is null || snapshot is null || snapshot.Gpus.Count == 0)
        {
            return;
        }

        try
        {
            _onSnapshot(snapshot);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Hardware] 共享硬件缓存回调异常（已忽略）：{ex}");
        }
    }
}
