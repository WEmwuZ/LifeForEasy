using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Hardware;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>硬件信息展示模型。</summary>
public sealed class HardwareViewModel : ObservableObject
{
    private HardwareSnapshot? _snapshot;
    private bool _isDetecting;

    /// <summary>最近一次探测结果。</summary>
    public HardwareSnapshot? Snapshot
    {
        get => _snapshot;
        private set
        {
            if (SetField(ref _snapshot, value))
            {
                OnPropertyChanged(nameof(CpuText));
                OnPropertyChanged(nameof(MemoryText));
                OnPropertyChanged(nameof(OsText));
                OnPropertyChanged(nameof(GpuItems));
                OnPropertyChanged(nameof(HasGpu));
                OnPropertyChanged(nameof(CapturedText));
            }
        }
    }

    /// <summary>是否正在检测。</summary>
    public bool IsDetecting
    {
        get => _isDetecting;
        private set => SetField(ref _isDetecting, value);
    }

    /// <summary>处理器文本。</summary>
    public string CpuText => Snapshot is null
        ? "—"
        : $"{Snapshot.CpuName}（{Snapshot.LogicalProcessorCount} 线程）";

    /// <summary>内存文本。</summary>
    public string MemoryText => Snapshot is null
        ? "—"
        : ResourceHelper.FormatBytes(Snapshot.TotalPhysicalMemoryBytes);

    /// <summary>系统文本。</summary>
    public string OsText => Snapshot is null
        ? "—"
        : $"Build {Snapshot.OsBuild}";

    /// <summary>是否检测到显卡。</summary>
    public bool HasGpu => Snapshot?.Gpus.Count > 0;

    /// <summary>显卡列表。</summary>
    public IReadOnlyList<GpuItemViewModel> GpuItems
        => Snapshot?.Gpus
            .Select(g => new GpuItemViewModel(g))
            .ToList() ?? [];

    /// <summary>检测时间文本。</summary>
    public string CapturedText => Snapshot is null
        ? string.Empty
        : $"检测于 {Snapshot.CapturedAt.ToLocalTime():HH:mm:ss}";

    /// <summary>执行一次探测。放到后台线程，不阻塞 UI。</summary>
    public async Task DetectAsync()
    {
        if (IsDetecting)
        {
            return;
        }

        IsDetecting = true;
        try
        {
            Snapshot = await Task.Run(() => AppServices.Current.HardwareDetector.Detect());
        }
        finally
        {
            IsDetecting = false;
        }
    }
}

/// <summary>单个显卡的展示模型。</summary>
public sealed class GpuItemViewModel(GpuInfo info)
{
    /// <summary>显卡名称。</summary>
    public string Name => info.Name;

    /// <summary>厂商名称。</summary>
    public string VendorName => info.Vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        GpuVendor.Microsoft => "Microsoft 基础适配器",
        _ => "未知厂商",
    };

    /// <summary>驱动版本。</summary>
    public string DriverText => string.IsNullOrWhiteSpace(info.DriverVersion)
        ? "驱动版本未知"
        : $"驱动 {info.DriverVersion}";

    /// <summary>是否为集成显卡。</summary>
    public string TypeText => info.IsIntegrated ? "集成显卡" : "独立显卡";

    /// <summary>是否有可展示的厂商引导。</summary>
    public bool HasGuide => info.HasVendorGuide;
}