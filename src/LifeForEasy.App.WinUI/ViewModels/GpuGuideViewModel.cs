using System.Diagnostics;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Guides;
using LifeForEasy.Core.Hardware;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 显卡引导展示模型。根据硬件探测结果自动匹配厂商内容。
/// </summary>
public sealed class GpuGuideViewModel : ObservableObject
{
    private HardwareSnapshot? _snapshot;
    private bool _isDetecting;
    private string _statusText = string.Empty;

    public GpuGuideViewModel()
    {
        Catalog = AppServices.Current.Content.Guides;
    }

    /// <summary>引导内容库。</summary>
    public GuideCatalog Catalog { get; }

    /// <summary>硬件快照。</summary>
    public HardwareSnapshot? Snapshot
    {
        get => _snapshot;
        private set
        {
            if (SetField(ref _snapshot, value))
            {
                OnPropertyChanged(nameof(DetectedVendorText));
                OnPropertyChanged(nameof(Sections));
                OnPropertyChanged(nameof(HasContent));
                OnPropertyChanged(nameof(NoContentText));
                OnPropertyChanged(nameof(IsDualGpu));
                OnPropertyChanged(nameof(DualGpuNote));
            }
        }
    }

    /// <summary>是否正在探测。</summary>
    public bool IsDetecting
    {
        get => _isDetecting;
        private set => SetField(ref _isDetecting, value);
    }

    /// <summary>识别到的厂商文本。</summary>
    public string DetectedVendorText
    {
        get
        {
            if (Snapshot is null)
            {
                return "正在识别硬件…";
            }

            var vendors = Snapshot.DetectedVendors
                .Select(VendorName)
                .Where(n => n.Length > 0)
                .ToList();

            return vendors.Count == 0
                ? "未识别到可提供引导的显卡"
                : $"已识别：{string.Join("、", vendors)}";
        }
    }

    /// <summary>是否为双显卡机型。</summary>
    public bool IsDualGpu => Snapshot?.HasDualGpu ?? false;

    /// <summary>双显卡说明。</summary>
    public string DualGpuNote => IsDualGpu
        ? "检测到双显卡（核显 + 独显）。请先装核显驱动再装独显驱动，并按需在系统设置中指定每个程序的图形首选项。"
        : string.Empty;

    /// <summary>按板块分组的内容。</summary>
    public IReadOnlyList<GuideSectionViewModel> Sections
    {
        get
        {
            if (Snapshot is null)
            {
                return [];
            }

            var entries = Catalog.ForSnapshot(Snapshot);
            return GuideCatalog.GroupBySection(entries)
                .Select(s => new GuideSectionViewModel(s, SetStatus))
                .ToList();
        }
    }

    /// <summary>是否有可展示内容。</summary>
    public bool HasContent => Sections.Count > 0;

    /// <summary>无内容时的说明。</summary>
    public string NoContentText
    {
        get
        {
            if (Catalog.LoadErrors.Count > 0)
            {
                return $"内容包加载失败：{string.Join("；", Catalog.LoadErrors)}";
            }

            return "当前硬件没有对应的厂商引导内容。";
        }
    }

    /// <summary>操作反馈。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>执行一次硬件探测。</summary>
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

    private static string VendorName(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        _ => string.Empty,
    };

    private void SetStatus(string message) => StatusText = message;
}

/// <summary>一个板块的展示模型。</summary>
public sealed class GuideSectionViewModel
{
    public GuideSectionViewModel(GuideSection section, Action<string> report)
    {
        Name = section.Name;
        Entries = section.Entries
            .Select(e => new GuideEntryViewModel(e, report))
            .ToList();
    }

    /// <summary>板块名。</summary>
    public string Name { get; }

    /// <summary>该板块下的条目。</summary>
    public IReadOnlyList<GuideEntryViewModel> Entries { get; }
}

/// <summary>单条引导内容的展示模型。</summary>
public sealed class GuideEntryViewModel
{
    private readonly Action<string> _report;
    private readonly GuideEntry _entry;

    public GuideEntryViewModel(GuideEntry entry, Action<string> report)
    {
        _entry = entry;
        _report = report;
    }

    /// <summary>标题。</summary>
    public string Title => _entry.Title;

    /// <summary>正文。</summary>
    public string Body => _entry.Body;

    /// <summary>来源标签（官方预置 / 社区贡献）。</summary>
    public string SourceLabel => _entry.SourceLabel;

    /// <summary>贡献者。</summary>
    public string Contributor => _entry.Contributor;

    /// <summary>验证日期。</summary>
    public string VerifiedText => $"验证于 {_entry.VerifiedOn:yyyy-MM-dd}";

    /// <summary>是否可能过期。</summary>
    public bool IsStale => _entry.IsStale(DateOnly.FromDateTime(DateTime.Now));

    /// <summary>过期提示。</summary>
    public string StaleText => IsStale ? "内容可能已过期" : string.Empty;

    /// <summary>风险标签。</summary>
    public string RiskLabel => _entry.Risk switch
    {
        Core.Tweaks.RiskLevel.Safe => string.Empty,
        Core.Tweaks.RiskLevel.Advanced => "需谨慎",
        Core.Tweaks.RiskLevel.Deep => "高风险",
        _ => string.Empty,
    };

    /// <summary>是否展示风险标签。</summary>
    public bool ShowRisk => _entry.Risk != Core.Tweaks.RiskLevel.Safe;

    /// <summary>是否提供第二链接。</summary>
    public bool HasSecondary => _entry.HasSecondary;

    /// <summary>第二链接文案。</summary>
    public string SecondaryText => "另一个官方入口";

    /// <summary>打开官方链接。</summary>
    public void OpenOfficial()
    {
        TryOpen(_entry.OfficialUrl);
    }

    /// <summary>打开第二官方链接。</summary>
    public void OpenSecondary()
    {
        if (_entry.HasSecondary)
        {
            TryOpen(_entry.SecondaryUrl!);
        }
    }

    private void TryOpen(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            _report($"已打开：{Title}");
        }
        catch (Exception ex)
        {
            _report($"打开失败：{ex.Message}");
        }
    }
}