namespace LifeForEasy.Core.Guides;

/// <summary>
/// 显卡引导诊断的默认业务服务：许可门控 → 只读探测 → 纯规则判定。
///
/// 约定：
///   - 未授予硬件信息读取许可时绝不调用 <see cref="IGpuProbe.Collect"/>，直接返回未评估诊断；
///   - 探测与判定放在后台线程（Task.Run），不阻塞调用方；
///   - 任何异常都在内部折叠为「未评估 / 全 Unknown」诊断，绝不向上抛；
///   - 单飞去抖：进行中的诊断任务被重复调用时复用同一个任务；
///   - 诊断结果不持久化（驱动与软件状态可随系统更新变化），每次重新采集。
/// </summary>
public sealed class GpuGuideDiagnosisProvider : IGpuGuideDiagnosisProvider
{
    private readonly IGpuProbe _probe;
    private readonly Func<bool> _isAllowed;
    private readonly Func<DateOnly> _todayProvider;
    private readonly object _gate = new();
    private Task<GpuGuideDiagnosis>? _inflight;

    public GpuGuideDiagnosisProvider(IGpuProbe probe, Func<bool> isAllowed, Func<DateOnly>? todayProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(isAllowed);
        _probe = probe;
        _isAllowed = isAllowed;
        _todayProvider = todayProvider ?? (() => DateOnly.FromDateTime(DateTime.Now));
    }

    /// <inheritdoc />
    public Task<GpuGuideDiagnosis> DiagnoseAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_inflight is { IsCompleted: false } running)
            {
                return running;
            }

            var task = Task.Run(() => DiagnoseCore(cancellationToken), cancellationToken);
            _inflight = task;
            return task;
        }
    }

    private GpuGuideDiagnosis DiagnoseCore(CancellationToken cancellationToken)
    {
        try
        {
            if (!_isAllowed())
            {
                return GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);
            }

            GpuProbeSnapshot snapshot;
            try
            {
                snapshot = _probe.Collect();
            }
            catch (Exception)
            {
                // 探测异常一律折叠：不向 UI 抛出，返回未评估诊断（不产生任何缺失告警）。
                return new GpuGuideDiagnosis(
                    [],
                    [],
                    [],
                    [],
                    false,
                    GpuDetectionConfidence.None,
                    "显卡探测发生异常，未能读取驱动与软件状态",
                    DateTimeOffset.Now);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);
            }

            return GpuGuideDiagnoser.Diagnose(snapshot, _todayProvider());
        }
        catch (Exception)
        {
            return GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);
        }
    }
}
