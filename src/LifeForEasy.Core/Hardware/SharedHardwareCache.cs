using System.Diagnostics;

namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 共享硬件缓存：线程安全地保存最近一次成功探测的 <see cref="HardwareSnapshot"/>，
/// 供显卡引导等模块直接复用，避免重复读取显卡（WMI / DXGI）。
///
/// 约定：
///   - 只缓存成功且至少包含一个显卡的有效快照；空快照或空显卡列表不覆盖已有有效数据；
///   - 读取属性返回快照引用（HardwareSnapshot 为不可变 record），读写通过锁保证可见性；
///   - 仅驻留进程内存，不写注册表、不落盘、不上传。
/// </summary>
public sealed class SharedHardwareCache
{
    private readonly object _sync = new();
    private HardwareSnapshot? _snapshot;
    private string? _source;
    private DateTimeOffset? _capturedAt;

    /// <summary>最近一次写入的有效硬件快照；从未写入时为 null。</summary>
    public HardwareSnapshot? Snapshot
    {
        get
        {
            lock (_sync)
            {
                return _snapshot;
            }
        }
    }

    /// <summary>是否已缓存含至少一个显卡的有效快照。</summary>
    public bool HasGpuSnapshot
    {
        get
        {
            lock (_sync)
            {
                return _snapshot is { Gpus.Count: > 0 };
            }
        }
    }

    /// <summary>快照的捕获时间；从未写入时为 null。</summary>
    public DateTimeOffset? CapturedAt
    {
        get
        {
            lock (_sync)
            {
                return _capturedAt;
            }
        }
    }

    /// <summary>快照来源（例如“普通权限探测”“管理员权限探测”），供诊断使用。</summary>
    public string? Source
    {
        get
        {
            lock (_sync)
            {
                return _source;
            }
        }
    }

    /// <summary>
    /// 写入最近一次成功探测的快照。快照为 null 或未包含任何显卡（Gpus 为空）时忽略，
    /// 不覆盖已有有效数据。
    /// </summary>
    /// <param name="snapshot">探测得到的硬件快照。</param>
    /// <param name="source">可选来源说明，仅用于诊断。</param>
    public void SetSnapshot(HardwareSnapshot? snapshot, string? source = null)
    {
        if (snapshot is null || snapshot.Gpus.Count == 0)
        {
            return;
        }

        lock (_sync)
        {
            _snapshot = snapshot;
            _source = source;
            _capturedAt = snapshot.CapturedAt == default ? DateTimeOffset.Now : snapshot.CapturedAt;
        }
    }

    /// <summary>清空缓存（例如用户关闭硬件信息许可时）。</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _snapshot = null;
            _source = null;
            _capturedAt = null;
        }
    }
}
