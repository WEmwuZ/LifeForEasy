using System.Diagnostics;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Elevation;
using LifeForEasy.Core.Guides;
using LifeForEasy.Core.Hardware;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 显卡引导展示模型：硬件快照（优先复用共享缓存 / 首次管理员只读采集）+
/// 驱动与厂商软件诊断 + 按厂商筛选的静态引导内容。
///
/// 流程约定（与硬件信息页一致）：
///   - 未开启硬件信息读取许可：不调用任何探测器，诊断未评估，页面只提示未开启许可；
///   - 共享缓存已有显卡快照：直接复用，不再重复 WMI/DXGI 探测；
///   - 首次进入且尚未处理管理员许可：先弹许可弹窗（允许 → UAC 管理员只读采集 → 写缓存并复用；
///     不允许/UAC 未通过 → 有限模式提示并回退普通权限探测一次）；
///   - 已处理过许可但无缓存：普通权限探测一次并写缓存；
///   - 诊断检测在后台线程完成，失败不影响静态引导展示；单飞，不并发重复采集。
/// </summary>
public sealed class GpuGuideViewModel : ObservableObject
{
    private readonly GuideCatalog? _catalog;
    private readonly IGpuGuideDiagnosisProvider? _diagnosisProvider;
    private readonly IHardwareDetector? _hardwareDetector;
    private readonly SharedHardwareCache? _hardwareCache;
    private readonly Func<string, SystemUriLaunchResult>? _uriLauncher;
    private readonly Func<ElevatedResponse>? _elevatedProbe;
    private readonly Func<HardwareReport, HardwareSnapshot?>? _captureAdminSnapshot;
    private readonly Func<bool>? _isHardwareInfoAllowed;
    private readonly Func<bool>? _isAdminPromptHandled;
    private readonly Action<bool>? _setAdminPromptHandled;
    private readonly Func<bool>? _isDeveloperModeEnabled;
    private readonly Func<GpuVendorSimulation>? _getSimulatedVendor;

    private HardwareSnapshot? _snapshot;
    private GpuGuideDiagnosis? _diagnosis;
    private bool _isDetecting;
    private bool _isLimitedMode;
    private bool _isSimulated;
    private string _statusText = string.Empty;
    private Task? _flowTask;

    /// <summary>
    /// 默认构造：从 AppServices 读取服务；全部依赖均可注入以便单测（无注入时延迟到使用时取 AppServices）。
    /// </summary>
    public GpuGuideViewModel(
        GuideCatalog? catalog = null,
        IGpuGuideDiagnosisProvider? diagnosisProvider = null,
        IHardwareDetector? hardwareDetector = null,
        SharedHardwareCache? hardwareCache = null,
        Func<string, SystemUriLaunchResult>? uriLauncher = null,
        Func<ElevatedResponse>? elevatedProbe = null,
        Func<HardwareReport, HardwareSnapshot?>? captureAdminSnapshot = null,
        Func<bool>? isHardwareInfoAllowed = null,
        Func<bool>? isAdminPromptHandled = null,
        Action<bool>? setAdminPromptHandled = null,
        Func<bool>? isDeveloperModeEnabled = null,
        Func<GpuVendorSimulation>? getSimulatedVendor = null)
    {
        _catalog = catalog;
        _diagnosisProvider = diagnosisProvider;
        _hardwareDetector = hardwareDetector;
        _hardwareCache = hardwareCache;
        _uriLauncher = uriLauncher;
        _elevatedProbe = elevatedProbe;
        _captureAdminSnapshot = captureAdminSnapshot;
        _isHardwareInfoAllowed = isHardwareInfoAllowed;
        _isAdminPromptHandled = isAdminPromptHandled;
        _setAdminPromptHandled = setAdminPromptHandled;
        _isDeveloperModeEnabled = isDeveloperModeEnabled;
        _getSimulatedVendor = getSimulatedVendor;
    }

    /// <summary>引导内容库。</summary>
    public GuideCatalog Catalog => _catalog ?? AppServices.Current.Content.Guides;

    private IGpuGuideDiagnosisProvider DiagnosisProvider
        => _diagnosisProvider ?? AppServices.Current.GpuGuideDiagnosis;

    private IHardwareDetector HardwareDetector
        => _hardwareDetector ?? AppServices.Current.HardwareDetector;

    private SharedHardwareCache? HardwareCache
        => _hardwareCache ?? AppServices.Current.HardwareCache;

    private bool IsHardwareInfoAllowed
        => _isHardwareInfoAllowed?.Invoke() ?? AppServices.Current.Preferences.IsHardwareInfoAllowed;

    private bool IsAdminPromptHandled
        => _isAdminPromptHandled?.Invoke() ?? AppServices.Current.Preferences.HardwareAdminPromptHandled;

    private bool IsDeveloperModeEnabled
        => _isDeveloperModeEnabled?.Invoke() ?? AppServices.Current.CommunityTutorialSettings.DeveloperModeEnabled;

    private GpuVendorSimulation RequestedSimulation
        => IsDeveloperModeEnabled
            ? GpuGuideSimulation.Normalize(_getSimulatedVendor?.Invoke() ?? AppServices.Current.Preferences.SimulatedGpuVendor)
            : GpuVendorSimulation.Local;

    /// <summary>当前是否正在展示开发者模拟的显卡内容（仅开发者模式且选择了非本机厂商）。</summary>
    public bool IsSimulated
    {
        get => _isSimulated;
        private set
        {
            if (SetField(ref _isSimulated, value))
            {
                RaiseDiagnosisDerivedProperties();
            }
        }
    }

    /// <summary>右上角开发者调试小字的可见性（仅模拟生效时显示）。</summary>
    public Visibility DeveloperDebugNoteVisibility
        => IsSimulated ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>右上角开发者调试小字。</summary>
    public string DeveloperDebugNote => "开发者调试模式，展示所有建议内容。";

    private void MarkAdminPromptHandled()
    {
        if (_setAdminPromptHandled is not null)
        {
            _setAdminPromptHandled(true);
        }
        else
        {
            AppServices.Current.Preferences.HardwareAdminPromptHandled = true;
        }
    }

    /// <summary>硬件快照（仅用于厂商识别与静态引导筛选）。</summary>
    public HardwareSnapshot? Snapshot
    {
        get => _snapshot;
        private set
        {
            if (SetField(ref _snapshot, value))
            {
                RaiseSnapshotDerivedProperties();
            }
        }
    }

    /// <summary>最近一次诊断结果；null 表示尚未诊断。</summary>
    public GpuGuideDiagnosis? Diagnosis
    {
        get => _diagnosis;
        private set
        {
            if (SetField(ref _diagnosis, value))
            {
                RaiseDiagnosisDerivedProperties();
            }
        }
    }

    /// <summary>是否正在探测或诊断。</summary>
    public bool IsDetecting
    {
        get => _isDetecting;
        private set
        {
            if (SetField(ref _isDetecting, value))
            {
                OnPropertyChanged(nameof(IsBusy));
            }
        }
    }

    /// <summary>忙碌状态（与 <see cref="IsDetecting"/> 同源）。</summary>
    public bool IsBusy => IsDetecting;

    /// <summary>是否因未取得管理员权限而处于有限模式。</summary>
    public bool IsLimitedMode
    {
        get => _isLimitedMode;
        private set => SetField(ref _isLimitedMode, value);
    }

    /// <summary>有限模式提示标题。</summary>
    public string LimitedModeTitle => "当前为有限模式";

    /// <summary>有限模式提示说明。</summary>
    public string LimitedModeHint
        => "未取得管理员权限，当前以普通权限读取显卡信息；部分驱动异常码与管理软件状态可能不完整，可在管理员权限下重新检测。";

    /// <summary>诊断摘要文本。</summary>
    public string DiagnosisSummaryText
    {
        get
        {
            var d = Diagnosis;
            if (d is null)
            {
                return string.Empty;
            }

            if (!d.IsEvaluated)
            {
                return "未评估：未开启硬件信息读取许可。";
            }

            if (d.Notices.Any(n => n.Severity >= GpuNoticeSeverity.Warning))
            {
                var count = d.Notices.Count(n => n.Severity >= GpuNoticeSeverity.Warning);
                return $"检测到 {count} 项需要处理的问题，详情见下方提醒。";
            }

            if (d.Notices.Any(n => n.Kind == GpuNoticeKind.NoGpuOrVirtual))
            {
                return "未检测到需要安装厂商驱动的显卡。";
            }

            return d.Confidence switch
            {
                GpuDetectionConfidence.High => "驱动与厂商软件状态正常。",
                GpuDetectionConfidence.Medium => "驱动与厂商软件状态基本正常，部分来源不可用。",
                _ => "部分驱动或软件状态无法确认，请参考下方提示。",
            };
        }
    }

    /// <summary>识别到的厂商文本。</summary>
    public string DetectedVendorText
    {
        get
        {
            if (Snapshot is null && Diagnosis is null)
            {
                return IsDetecting ? "正在识别硬件…" : "未识别到可提供引导的显卡";
            }

            var vendors = ResolveVendors()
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

    /// <summary>按板块分组的静态引导内容（优先按诊断相关厂商，未评估时回退快照识别到的厂商）。</summary>
    public IReadOnlyList<GuideSectionViewModel> Sections
    {
        get
        {
            var vendors = ResolveVendors();
            if (vendors.Count == 0)
            {
                return [];
            }

            var entries = Catalog.ForVendors(vendors);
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

    // ── 诊断派生视图 ──────────────────────────────────────

    /// <summary>适配器诊断列表。</summary>
    public IReadOnlyList<GpuAdapterDiagnosis> Adapters => Diagnosis?.Adapters ?? [];

    /// <summary>厂商软件检查列表。</summary>
    public IReadOnlyList<GpuComponentCheck> Components => Diagnosis?.Components ?? [];

    /// <summary>全部提醒（已按优先级排序）。</summary>
    public IReadOnlyList<GpuNotice> Notices => Diagnosis?.Notices ?? [];

    /// <summary>驱动类提醒（缺失/异常/禁用）。</summary>
    public IReadOnlyList<GpuNotice> DriverNotices => Notices
        .Where(n => n.Kind is GpuNoticeKind.DriverMissing or GpuNoticeKind.DriverFault or GpuNoticeKind.DriverDisabled)
        .ToList();

    /// <summary>软件类提醒（缺失/旧版/建议安装）。</summary>
    public IReadOnlyList<GpuNotice> SoftwareNotices => Notices
        .Where(n => n.Kind is GpuNoticeKind.SoftwareMissing or GpuNoticeKind.SoftwareOutdated or GpuNoticeKind.SoftwareRecommended)
        .ToList();

    /// <summary>提醒展示项（绑定到 InfoBar 列表）。</summary>
    public IReadOnlyList<GpuNoticeItemViewModel> NoticeItems
        => Notices.Select(n => new GpuNoticeItemViewModel(n)).ToList();

    /// <summary>
    /// 「当前状态」区的状态类提醒：除“驱动缺失 / 软件缺失”之外的全部提醒。
    /// 驱动缺失与软件缺失改由「建议操作」区以逐项建议展示。
    /// </summary>
    public IReadOnlyList<GpuNoticeItemViewModel> StatusNoticeItems
        => Notices
            .Where(n => n.Kind is not (GpuNoticeKind.DriverMissing or GpuNoticeKind.SoftwareMissing))
            .Select(n => new GpuNoticeItemViewModel(n))
            .ToList();

    /// <summary>
    /// 「建议操作」区条目：常规模式仅未安装的驱动/软件；开发者模拟模式展示所选厂商全部建议。
    /// </summary>
    public IReadOnlyList<GpuSuggestionItemViewModel> SuggestionItems
        => GpuGuideAdvicePlanner.Build(Diagnosis, IsSimulated)
            .Select(a => new GpuSuggestionItemViewModel(a))
            .ToList();

    /// <summary>是否有建议操作条目。</summary>
    public bool HasSuggestions => SuggestionItems.Count > 0;

    /// <summary>没有建议操作时的说明。</summary>
    public string SuggestionsEmptyText
    {
        get
        {
            if (Diagnosis is null)
            {
                return "尚未完成检测，暂无建议操作。";
            }

            if (!Diagnosis.IsEvaluated)
            {
                return "未开启硬件信息读取许可，无法生成建议操作。";
            }

            return "当前没有未安装的驱动或厂商软件，暂无建议操作。";
        }
    }

    /// <summary>「当前状态」区是否有内容。</summary>
    public bool HasCurrentStatusContent
        => HasAdapters || HasComponents || StatusNoticeItems.Count > 0;

    /// <summary>「当前状态」区没有任何内容时的说明。</summary>
    public string CurrentStatusEmptyText
    {
        get
        {
            if (Diagnosis is null)
            {
                return "尚未完成检测。";
            }

            if (!Diagnosis.IsEvaluated)
            {
                return "未开启硬件信息读取许可，未读取显卡状态。";
            }

            return "未检测到可展示的驱动或厂商软件状态。";
        }
    }

    /// <summary>适配器卡片列表。</summary>
    public IReadOnlyList<GpuAdapterCardViewModel> AdapterCards
        => Adapters.Select(a => new GpuAdapterCardViewModel(a)).ToList();

    /// <summary>组件卡片列表（已安装/未安装/状态未知 + 官方下载按钮）。</summary>
    public IReadOnlyList<GpuComponentCardViewModel> ComponentCards
        => Components.Select(c => new GpuComponentCardViewModel(c, IsDriverHealthyFor(c.Vendor))).ToList();

    /// <summary>是否有已评估的诊断结果（控制诊断区显示）。</summary>
    public bool HasDiagnosis => Diagnosis is { IsEvaluated: true };

    /// <summary>是否有适配器诊断卡片。</summary>
    public bool HasAdapters => AdapterCards.Count > 0;

    /// <summary>是否有组件卡片。</summary>
    public bool HasComponents => ComponentCards.Count > 0;

    /// <summary>是否存在无法确认的状态（部分来源失败等）。</summary>
    public bool IsDiagnosisUnknown
        => Diagnosis is { IsEvaluated: true } d
           && (d.Confidence < GpuDetectionConfidence.High
               || d.Adapters.Any(a => a.Status == GpuDriverStatus.Unknown)
               || d.Components.Any(c => c.State == GpuComponentState.Unknown));

    /// <summary>是否有未开启硬件信息的提示。</summary>
    public bool IsLicenseMissing
        => Diagnosis is { IsEvaluated: false }
           && Diagnosis.Notices.Any(n => n.Kind == GpuNoticeKind.LicenseNotGranted);

    /// <summary>
    /// 首次加载入口：由页面在 Loaded 时调用，传入管理员许可弹窗回调。
    /// 单飞：进行中的流程被重复触发时复用同一任务。
    /// </summary>
    public Task EnsureLoadedAsync(Func<Task<bool>> showAdminConsentAsync)
    {
        ArgumentNullException.ThrowIfNull(showAdminConsentAsync);
        return StartFlowAsync(showAdminConsentAsync);
    }

    /// <summary>
    /// 根据最新偏好刷新页面状态（导航进入时调用）：许可被关闭时清空旧快照与诊断，
    /// 避免展示已撤回许可的旧数据；保留静态引导内容由快照决定。
    /// </summary>
    public void RefreshFromPreferences()
    {
        // 开发者模拟：只展示纯虚拟数据，不读取真实硬件；优先于许可门控展示。
        if (TryApplySimulation())
        {
            return;
        }

        // 从模拟切回本机或退出开发者模式：清空模拟诊断，随后的 Loaded 会重新走真实检测。
        if (IsSimulated)
        {
            IsSimulated = false;
            Snapshot = null;
            Diagnosis = null;
            IsLimitedMode = false;
            StatusText = "已切回本机显卡检测，正在重新加载…";
        }

        if (!IsHardwareInfoAllowed)
        {
            _snapshot = null;
            _diagnosis = null;
            IsSimulated = false;
            OnPropertyChanged(nameof(Snapshot));
            OnPropertyChanged(nameof(Diagnosis));
            RaiseSnapshotDerivedProperties();
            RaiseDiagnosisDerivedProperties();
            IsLimitedMode = false;
            StatusText = "未开启硬件信息读取许可，无法检测驱动与显卡控制面板。";
        }
    }

    /// <summary>无故弹窗的重新检测入口（兼容旧调用）：复用缓存或普通探测 + 诊断。</summary>
    public Task DetectAsync() => StartFlowAsync(null);

    private Task StartFlowAsync(Func<Task<bool>>? showAdminConsentAsync)
    {
        if (_flowTask is { IsCompleted: false } running)
        {
            return running;
        }

        _flowTask = RunFlowAsync(showAdminConsentAsync);
        return _flowTask;
    }

    private async Task RunFlowAsync(Func<Task<bool>>? showAdminConsentAsync)
    {
        try
        {
            IsDetecting = true;

            // 开发者模拟模式：直接填充所选厂商的模拟诊断，不调用任何真实探测器，
            // 也不弹管理员许可窗口（纯虚拟数据）。
            if (TryApplySimulation())
            {
                return;
            }

            // 若刚从模拟切回本机：清空模拟数据后再走正常探测流程。
            if (IsSimulated)
            {
                IsSimulated = false;
                Snapshot = null;
                Diagnosis = null;
            }

            if (!IsHardwareInfoAllowed)
            {
                // 未许可：不调用任何探测器；只为页面提供未评估提示。
                Snapshot ??= HardwareSnapshot.Empty;
                Diagnosis = GpuGuideDiagnosis.NotEvaluated(DateTimeOffset.Now);
                StatusText = "尚未允许读取硬件信息，请在“设置”中开启后再检测。";
                return;
            }

            // 1) 共享缓存已有显卡信息：直接复用，不再重复探测。
            var cache = HardwareCache;
            if (cache is { HasGpuSnapshot: true, Snapshot: { } cached })
            {
                Snapshot = cached;
                await RunDiagnosisAsync();
                return;
            }

            // 2) 首次进入且尚未处理管理员许可：先询问；允许则管理员只读采集。
            var limited = false;
            if (!IsAdminPromptHandled && showAdminConsentAsync is not null)
            {
                StatusText = "正在确认硬件信息读取权限…";
                bool allowed;
                try
                {
                    allowed = await showAdminConsentAsync();
                }
                catch (Exception ex)
                {
                    // 弹窗异常：不写入“已处理”偏好，下次进入仍可再次询问。
                    Debug.WriteLine($"[GpuGuide] 管理员许可弹窗异常：{ex}");
                    allowed = false;
                    limited = true;
                    IsLimitedMode = true;
                }

                if (allowed)
                {
                    MarkAdminPromptHandled();
                    var adminOk = await RunAdminProbeAsync();
                    if (adminOk)
                    {
                        IsLimitedMode = false;
                        Snapshot = cache?.Snapshot ?? Snapshot;
                        await RunDiagnosisAsync();
                        return;
                    }

                    limited = true;
                    IsLimitedMode = true;
                }
                else
                {
                    if (!limited)
                    {
                        MarkAdminPromptHandled();
                    }

                    limited = true;
                    IsLimitedMode = true;
                }
            }

            // 3) 普通权限读取一次（有限模式回退，或已处理过许可但无缓存）。
            StatusText = "正在以普通权限读取显卡信息…";
            var detector = HardwareDetector;
            var snapshot = await Task.Run(() => detector.Detect());
            Snapshot = snapshot;
            if (snapshot.Gpus.Count > 0)
            {
                cache?.SetSnapshot(snapshot, "普通权限探测");
            }

            if (limited)
            {
                StatusText = "当前为有限模式：未取得管理员权限，已以普通权限读取显卡信息。";
            }

            await RunDiagnosisAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[GpuGuide] 显卡信息读取流程异常：{ex}");
            StatusText = "读取显卡信息时发生异常，已保留已有内容。";
        }
        finally
        {
            IsDetecting = false;
        }
    }

    /// <summary>
    /// 管理员只读采集：UAC → 助手采集 → 管理员报告转快照并写入共享缓存。
    /// 返回是否成功拿到包含显卡的快照；失败由调用方进入有限模式。
    /// </summary>
    private async Task<bool> RunAdminProbeAsync()
    {
        var cache = HardwareCache;
        try
        {
            StatusText = "正在申请管理员权限，请在系统弹窗中确认…";
            var probe = _elevatedProbe ?? AppServices.Current.ProbeHardwareElevated;
            var response = await Task.Run(probe);
            if (response is null || !response.Success || response.Hardware is null)
            {
                StatusText = "未取得管理员权限或授权未完成，将回退到普通权限读取。";
                return false;
            }

            var report = response.Hardware.ToReport();
            if (report.Groups.Count == 0)
            {
                return false;
            }

            HardwareSnapshot? snapshot;
            if (_captureAdminSnapshot is not null)
            {
                snapshot = _captureAdminSnapshot(report);
            }
            else
            {
                snapshot = HardwareReportSnapshot.FromReport(report, DateTimeOffset.Now);
                if (snapshot is { Gpus.Count: > 0 })
                {
                    cache?.SetSnapshot(snapshot, "管理员权限探测");
                }
            }

            if (snapshot is null || snapshot.Gpus.Count == 0)
            {
                StatusText = "已获得管理员权限，但未从管理员报告中识别到显卡。";
                return false;
            }

            Snapshot = snapshot;
            StatusText = "已获得管理员权限，已读取显卡信息。";
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[GpuGuide] 管理员权限显卡采集异常：{ex}");
            StatusText = "申请管理员权限时发生异常，将回退到普通权限读取。";
            return false;
        }
    }

    private async Task RunDiagnosisAsync()
    {
        try
        {
            StatusText = "正在检测显卡驱动与管理软件状态…";
            var diagnosis = await DiagnosisProvider.DiagnoseAsync();
            Diagnosis = diagnosis;
            StatusText = IsLimitedMode
                ? "当前为有限模式：已以普通权限读取显卡信息并完成基础检测。"
                : diagnosis.IsEvaluated
                    ? $"检测完成：{DiagnosisSummaryText}"
                    : "未开启硬件信息读取许可，无法检测驱动与显卡控制面板。";
        }
        catch (Exception ex)
        {
            // 诊断失败不影响静态引导：保留旧诊断（若有）并提示。
            Debug.WriteLine($"[GpuGuide] 诊断检测异常：{ex}");
            StatusText = "驱动与软件诊断失败，已保留静态引导内容。";
            if (Diagnosis is null)
            {
                Diagnosis = new GpuGuideDiagnosis(
                    [],
                    [],
                    [],
                    [],
                    false,
                    GpuDetectionConfidence.None,
                    "诊断检测异常",
                    DateTimeOffset.Now);
            }
        }
    }

    /// <summary>打开官方链接（经 SystemUriLauncher，提权态走 explorer 转交）。失败时在 StatusText 提示可复制地址。</summary>
    public void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            var result = _uriLauncher is not null
                ? _uriLauncher(url)
                : SystemUriLauncher.Launch(url);
            if (result.Succeeded)
            {
                StatusText = $"已打开：{url}";
            }
            else
            {
                var reason = string.IsNullOrWhiteSpace(result.FailureReason) ? "系统未能打开链接" : result.FailureReason;
                StatusText = $"打开失败：{reason}。可手动复制地址：{url}";
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[GpuGuide] 打开官方链接异常：{ex}");
            StatusText = $"打开失败：{ex.Message}。可手动复制地址：{url}";
        }
    }

    private IReadOnlyList<GpuVendor> ResolveVendors()
    {
        // 诊断已评估且有相关厂商：用诊断结果（含注册表兜底命中的厂商）；
        // 否则（未评估/无诊断）回退到快照识别到的厂商，保证静态引导不消失。
        if (Diagnosis is { IsEvaluated: true, RelevantVendors.Length: > 0 })
        {
            return Diagnosis.RelevantVendors;
        }

        if (Diagnosis is { IsEvaluated: false })
        {
            return Snapshot?.DetectedVendors ?? [];
        }

        // 诊断已评估但没有任何厂商：不回退到快照里的旧厂商（避免已拔出的卡/虚拟卡仍展示）。
        if (Diagnosis is { IsEvaluated: true })
        {
            return [];
        }

        return Snapshot?.DetectedVendors ?? [];
    }

    private bool IsDriverHealthyFor(GpuVendor vendor)
    {
        var d = Diagnosis;
        if (d is null || !d.IsEvaluated)
        {
            return false;
        }

        var adapters = d.Adapters.Where(a => a.Vendor == vendor && a.Status != GpuDriverStatus.NotApplicable).ToList();
        return adapters.Count > 0 && adapters.All(a => a.Status == GpuDriverStatus.Healthy);
    }

    private void RaiseSnapshotDerivedProperties()
    {
        OnPropertyChanged(nameof(DetectedVendorText));
        OnPropertyChanged(nameof(Sections));
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(NoContentText));
        OnPropertyChanged(nameof(IsDualGpu));
        OnPropertyChanged(nameof(DualGpuNote));
        OnPropertyChanged(nameof(ComponentCards));
    }

    private void RaiseDiagnosisDerivedProperties()
    {
        OnPropertyChanged(nameof(Adapters));
        OnPropertyChanged(nameof(Components));
        OnPropertyChanged(nameof(Notices));
        OnPropertyChanged(nameof(DriverNotices));
        OnPropertyChanged(nameof(SoftwareNotices));
        OnPropertyChanged(nameof(NoticeItems));
        OnPropertyChanged(nameof(StatusNoticeItems));
        OnPropertyChanged(nameof(SuggestionItems));
        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(SuggestionsEmptyText));
        OnPropertyChanged(nameof(HasCurrentStatusContent));
        OnPropertyChanged(nameof(CurrentStatusEmptyText));
        OnPropertyChanged(nameof(DeveloperDebugNoteVisibility));
        OnPropertyChanged(nameof(DeveloperDebugNote));
        OnPropertyChanged(nameof(AdapterCards));
        OnPropertyChanged(nameof(ComponentCards));
        OnPropertyChanged(nameof(HasDiagnosis));
        OnPropertyChanged(nameof(HasAdapters));
        OnPropertyChanged(nameof(HasComponents));
        OnPropertyChanged(nameof(IsDiagnosisUnknown));
        OnPropertyChanged(nameof(IsLicenseMissing));
        OnPropertyChanged(nameof(DiagnosisSummaryText));
        OnPropertyChanged(nameof(DetectedVendorText));
        OnPropertyChanged(nameof(Sections));
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(NoContentText));
    }

    private static string VendorName(GpuVendor vendor) => vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        _ => string.Empty,
    };

    private void SetStatus(string message) => StatusText = message;

    /// <summary>
    /// 应用开发者模拟（仅在开发者模式开启且选择了非本机厂商时）：
    /// 用纯数据构造的模拟厂商显卡与“软件全部未安装”的诊断替换当前视图。
    /// 返回是否已进入模拟展示。
    /// </summary>
    private bool TryApplySimulation()
    {
        var option = RequestedSimulation;
        if (GpuGuideSimulation.SimulatedVendor(option) is null)
        {
            return false;
        }

        var (snapshot, diagnosis) = GpuGuideSimulation.Build(option);
        Snapshot = snapshot;
        Diagnosis = diagnosis;
        IsSimulated = true;
        IsLimitedMode = false;
        StatusText = $"开发者调试模式：已模拟读取 {GpuGuideSimulation.DisplayName(option)} 显卡，建议内容展示全部。";
        return true;
    }
}

/// <summary>一条诊断提醒的展示项（绑定到 InfoBar 列表）。</summary>
public sealed class GpuNoticeItemViewModel
{
    private readonly GpuNotice _notice;

    public GpuNoticeItemViewModel(GpuNotice notice)
    {
        _notice = notice;
    }

    /// <summary>InfoBar 严重级别。</summary>
    public InfoBarSeverity Severity => _notice.Severity switch
    {
        GpuNoticeSeverity.Critical => InfoBarSeverity.Error,
        GpuNoticeSeverity.Warning => InfoBarSeverity.Warning,
        _ => InfoBarSeverity.Informational,
    };

    public string Title => _notice.Title;

    public string Detail => _notice.Detail;

    public string? PrimaryUrl => _notice.OfficialUrl;

    public string? SecondaryUrl => _notice.SecondaryUrl;

    public bool HasPrimaryUrl => !string.IsNullOrWhiteSpace(PrimaryUrl);

    public bool HasSecondaryUrl => !string.IsNullOrWhiteSpace(SecondaryUrl);

    public string PrimaryButtonText
        => _notice.Kind is GpuNoticeKind.SoftwareOutdated or GpuNoticeKind.SoftwareRecommended
            ? "前往官方页面"
            : "官方下载";

    public string SecondaryButtonText
        => _notice.Kind == GpuNoticeKind.SoftwareMissing ? "其他官方入口" : "备用官方入口";
}

/// <summary>单个显示适配器驱动状态卡片。</summary>
public sealed class GpuAdapterCardViewModel
{
    private readonly GpuAdapterDiagnosis _adapter;

    public GpuAdapterCardViewModel(GpuAdapterDiagnosis adapter)
    {
        _adapter = adapter;
    }

    public string Name => _adapter.Name;

    public string VendorText => _adapter.Vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        GpuVendor.Microsoft => "Microsoft",
        _ => "未知厂商",
    };

    /// <summary>驱动状态中文标签。</summary>
    public string StatusText => _adapter.Status switch
    {
        GpuDriverStatus.Healthy => "驱动正常",
        GpuDriverStatus.Missing => "缺少驱动",
        GpuDriverStatus.Fault => "驱动异常",
        GpuDriverStatus.Disabled => "设备已禁用",
        GpuDriverStatus.Unknown => "状态未知",
        GpuDriverStatus.NotApplicable => "不适用",
        _ => "状态未知",
    };

    public string Reason => _adapter.Reason;

    /// <summary>驱动版本与日期文本（有则显示）。</summary>
    public string DriverInfoText
    {
        get
        {
            var version = string.IsNullOrWhiteSpace(_adapter.DriverVersion) ? "未知" : _adapter.DriverVersion;
            var date = string.IsNullOrWhiteSpace(_adapter.DriverDate) ? null : _adapter.DriverDate;
            return date is null
                ? $"驱动版本：{version}"
                : $"驱动版本：{version} · 驱动日期：{date}";
        }
    }

    /// <summary>是否需要标红提醒（非健康状态）。</summary>
    public bool IsProblem => _adapter.Status is GpuDriverStatus.Missing or GpuDriverStatus.Fault or GpuDriverStatus.Disabled;
}

/// <summary>单个厂商软件（控制面板 / 管理软件）状态卡片。</summary>
public sealed class GpuComponentCardViewModel
{
    private readonly GpuComponentCheck _component;

    public GpuComponentCardViewModel(GpuComponentCheck component, bool isDriverHealthy)
    {
        _component = component;
        IsDriverHealthy = isDriverHealthy;
    }

    public string DisplayName => _component.DisplayName;

    public string VendorText => _component.Vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        _ => string.Empty,
    };

    /// <summary>组件状态中文标签。</summary>
    public string StatusText => _component.State switch
    {
        GpuComponentState.Present => "已安装",
        GpuComponentState.Missing => "未安装",
        _ => "状态未知",
    };

    /// <summary>状态补充说明（旧版/可选/需驱动恢复）。</summary>
    public string NoteText
    {
        get
        {
            if (_component.State == GpuComponentState.Present)
            {
                if (!IsDriverHealthy)
                {
                    return "需驱动恢复后使用";
                }

                return _component.IsLegacy ? "旧版" : string.Empty;
            }

            if (_component.State == GpuComponentState.Unknown)
            {
                return "无法确认是否已安装";
            }

            return _component.IsOptional ? "可选组件" : string.Empty;
        }
    }

    public bool HasNote => !string.IsNullOrEmpty(NoteText);

    public string VersionText
        => string.IsNullOrWhiteSpace(_component.InstalledVersion) ? string.Empty : $"版本：{_component.InstalledVersion}";

    public bool HasVersion => !string.IsNullOrEmpty(VersionText);

    /// <summary>是否需要在卡片上以警示色展示（确认缺失且非可选组件）。</summary>
    public bool IsProblem => _component.State == GpuComponentState.Missing;

    /// <summary>缺失时显示“官方下载”按钮。</summary>
    public bool ShowDownloadButton => _component.State == GpuComponentState.Missing && HasPrimaryUrl;

    public bool HasPrimaryUrl => !string.IsNullOrWhiteSpace(_component.OfficialUrl);

    public bool HasSecondaryUrl => !string.IsNullOrWhiteSpace(_component.SecondaryUrl);

    /// <summary>缺失时显示“其他官方入口”按钮。</summary>
    public bool ShowSecondaryButton => _component.State == GpuComponentState.Missing && HasSecondaryUrl;

    public string? PrimaryUrl => _component.OfficialUrl;

    public string? SecondaryUrl => _component.SecondaryUrl;

    public string PrimaryButtonText => "官方下载";

    public string SecondaryButtonText => "其他官方入口";

    /// <summary>驱动是否健康（用于“需驱动恢复后使用”附注）。</summary>
    public bool IsDriverHealthy { get; }
}

/// <summary>「建议操作」区的一条建议：安装未安装的驱动 / 软件，带官方入口。</summary>
public sealed class GpuSuggestionItemViewModel
{
    private readonly GpuGuideAdvice _advice;

    public GpuSuggestionItemViewModel(GpuGuideAdvice advice)
    {
        _advice = advice;
    }

    public string Title => _advice.Title;

    public string Detail => _advice.Detail;

    public string? PrimaryUrl => _advice.OfficialUrl;

    public string? SecondaryUrl => _advice.SecondaryUrl;

    public bool HasPrimaryUrl => _advice.HasOfficialUrl;

    public bool HasSecondaryUrl => _advice.HasSecondaryUrl;

    public string PrimaryButtonText => "官方下载";

    public string SecondaryButtonText
        => _advice.Kind == GpuAdviceKind.Driver ? "备用官方入口" : "其他官方入口";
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
