using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Hardware;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>硬件信息页的一个字段展示项。</summary>
public sealed class HardwareFieldViewModel
{
    public HardwareFieldViewModel(HardwareField field)
    {
        Name = field.Name;
        Value = field.DisplayValue;
        Source = field.Source;
        Status = field.EffectiveStatus;
        IsPermissionDenied = field.IsPermissionDenied;
        IsCollectionFailure = field.IsCollectionFailure;

        // 仪表盘明细表的状态 chip 与条形图统计共用 Core 的纯逻辑分类。
        var state = HardwareDashboard.Classify(field);
        StatusText = state switch
        {
            HardwareDashboardFieldState.Success => "已读取",
            HardwareDashboardFieldState.NotFound => "未检测",
            HardwareDashboardFieldState.PermissionDenied => "权限不足",
            HardwareDashboardFieldState.CollectionFailure => "采集异常",
            _ => "未知",
        };
        IsSuccessStatus = state == HardwareDashboardFieldState.Success;
        IsNeutralStatus = state is HardwareDashboardFieldState.NotFound or HardwareDashboardFieldState.Unknown;
        IsErrorStatus = state is HardwareDashboardFieldState.PermissionDenied
            or HardwareDashboardFieldState.CollectionFailure;
    }

    /// <summary>字段名。</summary>
    public string Name { get; }

    /// <summary>字段值。缺失时为“未知”，权限被拒时为“权限不足”。</summary>
    public string Value { get; }

    /// <summary>取值来源。</summary>
    public string Source { get; }

    /// <summary>该字段是否因权限不足而未能读取。</summary>
    public bool IsPermissionDenied { get; }

    /// <summary>该字段的采集状态码。</summary>
    public HardwareCollectionStatus Status { get; }

    /// <summary>该字段是否因组件缺失、WMI 查询失败或其它采集异常而不可用。</summary>
    public bool IsCollectionFailure { get; }

    /// <summary>仪表盘明细表的状态 chip 文案：已读取 / 未检测 / 未知 / 权限不足 / 采集异常。</summary>
    public string StatusText { get; }

    /// <summary>是否已读取到有效值（绿色 chip）。</summary>
    public bool IsSuccessStatus { get; }

    /// <summary>是否为未知或未检测到（灰色 chip）。</summary>
    public bool IsNeutralStatus { get; }

    /// <summary>是否为权限不足或采集异常（红色 chip）。</summary>
    public bool IsErrorStatus { get; }
}

/// <summary>硬件信息页的一个分组展示项。</summary>
public sealed class HardwareGroupViewModel
{
    public HardwareGroupViewModel(HardwareGroup group, bool showChannelInfo = false, string channelText = "")
    {
        Key = group.Key;
        Title = group.Title;
        Fields = group.Fields.Select(f => new HardwareFieldViewModel(f)).ToList();
        ShowChannelInfo = showChannelInfo;
        ChannelText = channelText;
        HasPermissionDenied = group.HasPermissionDenied;
    }

    /// <summary>分组键。</summary>
    public string Key { get; }

    /// <summary>分组标题。</summary>
    public string Title { get; }

    /// <summary>分组下的字段。</summary>
    public IReadOnlyList<HardwareFieldViewModel> Fields { get; }

    /// <summary>是否在分组标题旁显示非 Retail 说明图标（仅系统分组）。</summary>
    public bool ShowChannelInfo { get; }

    /// <summary>渠道文本，供说明弹窗展示。</summary>
    public string ChannelText { get; }

    /// <summary>该分组是否没有任何字段（例如未检测到显卡与显示器）。</summary>
    public bool HasNoFields => Fields.Count == 0;

    /// <summary>该分组是否存在因权限不足而未能读取的字段。</summary>
    public bool HasPermissionDenied { get; }

    /// <summary>该分组是否存在采集异常字段。</summary>
    public bool HasCollectionFailure => Fields.Any(f => f.IsCollectionFailure);

    /// <summary>是否采集到有效数据。</summary>
    public bool HasData
        => Fields.Any(f => !string.Equals(f.Value, HardwareReport.UnknownText, StringComparison.Ordinal));
}

/// <summary>仪表盘 KPI 卡的展示项：只包含指标名称、数值、真实状态 chip 与一行说明。</summary>
public sealed class HardwareDashboardKpiItem
{
    public HardwareDashboardKpiItem(HardwareDashboardKpi kpi)
    {
        Title = kpi.Title;
        Value = kpi.Value;
        ChipText = kpi.StatusText;
        Caption = kpi.Caption;
        IsPositive = kpi.Tone == HardwareDashboardTone.Positive;
        IsNegative = kpi.Tone == HardwareDashboardTone.Negative;
        IsNeutral = kpi.Tone == HardwareDashboardTone.Neutral;
    }

    /// <summary>指标名称。</summary>
    public string Title { get; }

    /// <summary>指标数值（真实字段原值；尚未检测时为“—”，缺失时为“未知”）。</summary>
    public string Value { get; }

    /// <summary>真实状态 chip 文案（没有变化率时不编造变化率）。</summary>
    public string ChipText { get; }

    /// <summary>第三行灰色来源说明。</summary>
    public string Caption { get; }

    /// <summary>状态是否为正常/成功（绿色）。</summary>
    public bool IsPositive { get; }

    /// <summary>状态是否为异常或权限不足（红色）。</summary>
    public bool IsNegative { get; }

    /// <summary>状态是否为未知/中性（灰色）。</summary>
    public bool IsNeutral { get; }
}

/// <summary>仪表盘「分组字段读取完成度」条形图的一行。</summary>
public sealed class HardwareDashboardProgressItem
{
    /// <summary>
    /// 条形填充的视觉坐标基准宽度：XAML 用固定 100 宽的 Viewbox 内容，
    /// 再由 Viewbox 拉伸到实际列宽，因此不需要把像素宽度写死在数据里。
    /// </summary>
    public const double BarScaleWidth = 100d;

    public HardwareDashboardProgressItem(HardwareDashboardGroupProgress progress)
    {
        Key = progress.Key;
        Title = progress.Title;
        CountText = $"{progress.ReadableCount} / {progress.TotalCount}";
        BarWidth = Math.Clamp(progress.Ratio, 0d, 1d) * BarScaleWidth;
    }

    /// <summary>分组键。</summary>
    public string Key { get; }

    /// <summary>分组标题。</summary>
    public string Title { get; }

    /// <summary>已读取字段数 / 总字段数。</summary>
    public string CountText { get; }

    /// <summary>条形填充宽度（0~100 视觉单位，由 Viewbox 等比映射到实际列宽）。</summary>
    public double BarWidth { get; }
}

/// <summary>仪表盘「安全与虚拟化状态构成」条形图的一行。</summary>
public sealed class HardwareDashboardBreakdownItem
{
    public HardwareDashboardBreakdownItem(string title, int count, int total, HardwareDashboardTone tone)
    {
        Title = title;
        CountText = $"{count} / {total}";
        var ratio = total > 0 ? (double)count / total : 0d;
        BarWidth = Math.Clamp(ratio, 0d, 1d) * HardwareDashboardProgressItem.BarScaleWidth;
        IsPositive = tone == HardwareDashboardTone.Positive;
        IsNegative = tone == HardwareDashboardTone.Negative;
        IsNeutral = tone == HardwareDashboardTone.Neutral;
    }

    /// <summary>类别名称（已启用 / 已关闭 / 未知/其他 / 权限不足 / 采集异常）。</summary>
    public string Title { get; }

    /// <summary>该类字段数 / 安全分组总字段数。</summary>
    public string CountText { get; }

    /// <summary>条形填充宽度（0~100 视觉单位，由 Viewbox 等比映射到实际列宽）。</summary>
    public double BarWidth { get; }

    /// <summary>是否绿色（正常）。</summary>
    public bool IsPositive { get; }

    /// <summary>是否红色（异常或权限不足）。</summary>
    public bool IsNegative { get; }

    /// <summary>是否灰色（未知或已关闭等中性状态）。</summary>
    public bool IsNeutral { get; }
}

/// <summary>仪表盘辅助信息卡的一条事实（标签 + 真实原值）。</summary>
public sealed class HardwareDashboardFactItem
{
    public HardwareDashboardFactItem(HardwareDashboardFact fact)
    {
        Label = fact.Label;
        Value = fact.Value;
    }

    /// <summary>事实标签。</summary>
    public string Label { get; }

    /// <summary>真实值（缺失时为“未知”）。</summary>
    public string Value { get; }
}

/// <summary>仪表盘侧栏导航项（「概览」或某个硬件分组），带可通知的选中态。</summary>
public sealed class HardwareDashboardNavItem : ObservableObject
{
    private bool _isSelected;

    public HardwareDashboardNavItem(string key, string title, string glyph)
    {
        Key = key;
        Title = title;
        Glyph = glyph;
    }

    /// <summary>分区键：overview 或 HardwareReport 的分组键。</summary>
    public string Key { get; }

    /// <summary>导航项标题。</summary>
    public string Title { get; }

    /// <summary>FontIcon 字形。</summary>
    public string Glyph { get; }

    /// <summary>当前是否选中（选中项白 10% 底 + 纯白文字）。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetField(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(IsNotSelected));
            }
        }
    }

    /// <summary>未选中（供 InverseBoolToVisibility 切换普通文字颜色）。</summary>
    public bool IsNotSelected => !_isSelected;
}

/// <summary>
/// 硬件信息展示模型。统一消费 <see cref="IHardwareInfoProvider"/> 返回的同级分组，
/// 显卡不再单独分列，而是与显示器一起放在 display 分组。
///
/// 状态机约定：
///   - 检测与申请权限都由单飞任务承载，重复触发只会等待同一个任务，不会互相阻塞或丢弃结束回调；
///   - 首次打开硬件信息页（已允许读取但尚未处理管理员许可弹窗）走 EnsureLoadedAsync：
///     先弹窗询问是否允许，再按选择直接走管理员只读采集或普通权限有限模式，不预先做普通探测；
///     已处理过（HardwareAdminPromptHandled=true）时保持原有 Loaded 自动普通探测行为；
///   - 所有状态字段只在 UI 线程同步更新（每次 await 之后恢复到调用上下文）；
///   - <see cref="PermissionState"/> 是界面权限显示的唯一依据，
///     <see cref="IsDetecting"/> / <see cref="IsRequestingAdmin"/> 变化只影响忙碌与按钮可用性，
///     不让检测任务阻塞已有报告的“申请权限”按钮；
///   - 管理员采集合并成功后以递增的版本号丢弃更早启动、已过时的普通检测结果。
/// </summary>
public sealed class HardwareViewModel : ObservableObject
{
    private HardwareReport? _report;
    private HardwarePermissionState _permissionState = HardwarePermissionState.Unknown;
    private bool _isDetecting;
    private bool _isRequestingAdmin;
    private bool _isNonRetail;
    private string _channelText = string.Empty;
    private string _capturedText = string.Empty;
    private string _statusText = string.Empty;
    private Task? _detectTask;
    private Task? _probeTask;
    private Task? _firstLoadTask;
    private HardwareFirstLoadFlow? _firstLoadFlow;
    private int _reportVersion;
    private bool _adminGranted;
    private HardwareCollectionStatus? _adminProbeFailure;
    private const string DashboardOverviewKey = "overview";
    private static readonly string[] DashboardSectionKeys =
    [
        DashboardOverviewKey,
        HardwareReport.SystemKey,
        HardwareReport.ProcessorKey,
        HardwareReport.BoardKey,
        HardwareReport.MemoryKey,
        HardwareReport.DisplayKey,
        HardwareReport.SecurityKey,
    ];
    private bool _dashboardLayoutEnabled = true;
    private string _selectedDashboardSectionKey = DashboardOverviewKey;
    private string _dashboardLayoutFeedbackText = string.Empty;
    private IReadOnlyList<HardwareDashboardNavItem>? _dashboardNavItems;

    /// <summary>最近一次探测得到的分组报告。</summary>
    public HardwareReport? Report
    {
        get => _report;
        private set
        {
            // HardwareReport 是 record（按值比较）。重新检测得到内容相同的报告时，
            // SetField 会认为“没变”而跳过通知；这里改为按引用判断，确保界面总能收到刷新。
            if (ReferenceEquals(_report, value))
            {
                return;
            }

            _report = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Groups));
            RaisePermissionDerivedProperties();
            RaiseDashboardDerivedProperties();
        }
    }

    /// <summary>
    /// 当前管理员权限状态。界面上的按钮、警示条与提示文案均由此状态驱动：
    /// Unknown 尚未取得报告；Denied 存在“权限不足”字段；
    /// Granted 已通过管理员采集并合并；NotRequired 普通权限即可读全；
    /// Unavailable 采集异常（组件缺失/查询失败等），不显示“申请权限”。
    /// </summary>
    public HardwarePermissionState PermissionState
    {
        get => _permissionState;
        private set
        {
            if (SetField(ref _permissionState, value))
            {
                RaisePermissionDerivedProperties();
            }
        }
    }

    /// <summary>全部分组，按 system / processor / board / memory / display / security 排列。</summary>
    public IReadOnlyList<HardwareGroupViewModel> Groups
        => Report?.Groups
            .Select(g => new HardwareGroupViewModel(
                g,
                showChannelInfo: string.Equals(g.Key, HardwareReport.SystemKey, StringComparison.Ordinal) && _isNonRetail,
                channelText: _channelText))
            .ToList() ?? [];

    /// <summary>是否启用仪表盘布局（默认启用；持久化于用户偏好，由页头模块内按钮切换）。</summary>
    public bool IsDashboardLayoutEnabled => _dashboardLayoutEnabled;

    /// <summary>是否显示经典分组卡片布局（仪表盘布局关闭时的视图）。</summary>
    public bool IsClassicLayoutEnabled => !_dashboardLayoutEnabled;

    /// <summary>
    /// 页头「仪表盘布局」开关按钮的文案，直接表明当前状态。
    /// 点击只切换展示布局与偏好，不重新采集，也不改动检测/权限/提示条状态。
    /// </summary>
    public string DashboardLayoutButtonText
        => _dashboardLayoutEnabled ? "仪表盘布局：已开启" : "仪表盘布局：已关闭";

    /// <summary>最近一次切换布局后的反馈文本（独立于检测状态文本 StatusText）。</summary>
    public string DashboardLayoutFeedbackText
    {
        get => _dashboardLayoutFeedbackText;
        private set => SetField(ref _dashboardLayoutFeedbackText, value);
    }

    /// <summary>当前选中的仪表盘侧栏分区（overview 或分组键）。</summary>
    public string SelectedDashboardSectionKey => _selectedDashboardSectionKey;

    /// <summary>是否尚未取得报告（未检测或未允许读取硬件信息）。</summary>
    public bool IsDashboardEmpty => Report is null;

    /// <summary>仪表盘侧栏导航项：「概览」+ 各硬件分组（顺序固定）。</summary>
    public IReadOnlyList<HardwareDashboardNavItem> DashboardNavItems
        => _dashboardNavItems ??= CreateDashboardNavItems();

    /// <summary>仪表盘 KPI 卡（全部由真实报告字段推导，不编造变化率/使用率/温度）。</summary>
    public IReadOnlyList<HardwareDashboardKpiItem> DashboardKpis
        => HardwareDashboard.BuildKpis(Report)
            .Select(kpi => new HardwareDashboardKpiItem(kpi))
            .ToList();

    /// <summary>仪表盘分组字段读取完成度条形图数据（已读取字段数 / 总字段数）。</summary>
    public IReadOnlyList<HardwareDashboardProgressItem> DashboardGroupProgress
        => HardwareDashboard.BuildGroupProgress(Report)
            .Select(progress => new HardwareDashboardProgressItem(progress))
            .ToList();

    /// <summary>仪表盘安全与虚拟化状态构成数据（已启用/已关闭/未知其他/权限不足/采集异常）。</summary>
    public IReadOnlyList<HardwareDashboardBreakdownItem> DashboardSecurityBreakdown
    {
        get
        {
            var breakdown = HardwareDashboard.BuildSecurityBreakdown(Report);
            return
            [
                new HardwareDashboardBreakdownItem(
                    "已启用", breakdown.Enabled, breakdown.Total, HardwareDashboardTone.Positive),
                new HardwareDashboardBreakdownItem(
                    "已关闭", breakdown.Disabled, breakdown.Total, HardwareDashboardTone.Neutral),
                new HardwareDashboardBreakdownItem(
                    "未知/其他", breakdown.Unknown, breakdown.Total, HardwareDashboardTone.Neutral),
                new HardwareDashboardBreakdownItem(
                    "权限不足", breakdown.PermissionDenied, breakdown.Total, HardwareDashboardTone.Negative),
                new HardwareDashboardBreakdownItem(
                    "采集异常", breakdown.Failure, breakdown.Total, HardwareDashboardTone.Negative),
            ];
        }
    }

    /// <summary>仪表盘辅助信息卡的事实摘要（分组数、已读取字段、系统版本/架构/启动模式、内存插槽）。</summary>
    public IReadOnlyList<HardwareDashboardFactItem> DashboardFacts
        => HardwareDashboard.BuildFacts(Report)
            .Select(fact => new HardwareDashboardFactItem(fact))
            .ToList();

    /// <summary>是否正在检测。</summary>
    public bool IsDetecting
    {
        get => _isDetecting;
        private set
        {
            if (SetField(ref _isDetecting, value))
            {
                RaiseBusyDerivedProperties();
            }
        }
    }

    /// <summary>是否正在申请管理员权限并等待授权结果。</summary>
    public bool IsRequestingAdmin
    {
        get => _isRequestingAdmin;
        private set
        {
            if (SetField(ref _isRequestingAdmin, value))
            {
                RaiseBusyDerivedProperties();
            }
        }
    }

    /// <summary>当前是否有任一检测/提权流程在进行。</summary>
    public bool IsBusy => IsDetecting || IsRequestingAdmin;

    /// <summary>
    /// 是否处于有限模式：用户在首次许可弹窗点「不允许」/关闭弹窗，或 UAC 被取消 / 提权失败后，
    /// 只以普通权限读取硬件信息。管理员采集成功后自动退出有限模式。
    /// </summary>
    public bool IsLimitedMode => _firstLoadFlow?.Phase == HardwareFirstLoadPhase.Limited;

    /// <summary>有限模式提示条的标题。</summary>
    public string LimitedModeTitleText
        => IsLimitedMode ? HardwareFirstLoadMessages.LimitedModeTitle : string.Empty;

    /// <summary>
    /// 有限模式的突出提示：「当前为有限模式：仅展示普通权限可读取的硬件信息；
    /// TPM、BitLocker、VBS 等进阶内容需要管理员权限，可点击『申请权限』授权。」
    /// </summary>
    public string LimitedModeHintText
        => IsLimitedMode ? HardwareFirstLoadMessages.LimitedModeHint : string.Empty;

    /// <summary>当前是否处于“存在权限不足字段”的状态（决定显示警示条与“申请权限”按钮）。</summary>
    public bool HasPermissionDenied => PermissionState == HardwarePermissionState.Denied;

    /// <summary>
    /// 当前采集状态（与权限状态分开）：区分尚未检测、正在检测、正常、需要管理员权限、
    /// 组件不可用、查询失败与其它采集失败。界面据此展示明确原因，不直接显示底层异常消息。
    /// </summary>
    public HardwareCollectionState CollectionState
    {
        get
        {
            if (IsDetecting && Report is null)
            {
                return HardwareCollectionState.Collecting;
            }

            var activeFailure = ActiveFailureStatus;
            if (activeFailure != HardwareCollectionStatus.Unknown)
            {
                return HardwareCollectionStatusRules.ToCollectionState(activeFailure);
            }

            return HardwareCollectionStatusRules.DetermineCollectionState(
                Report,
                _adminGranted,
                IsDetecting);
        }
    }

    /// <summary>是否处于采集异常状态（组件不可用 / WMI 查询失败 / 其它采集失败）。</summary>
    public bool HasCollectionFailure
        => ActiveFailureStatus != HardwareCollectionStatus.Unknown;

    /// <summary>采集状态的简明展示文本（不包含任何底层异常消息）。</summary>
    public string CollectionStatusText => CollectionState switch
    {
        HardwareCollectionState.Unknown => "采集状态：尚未检测",
        HardwareCollectionState.Collecting => "采集状态：正在检测…",
        HardwareCollectionState.Normal => "采集状态：正常",
        HardwareCollectionState.PermissionRequired => "采集状态：部分安全状态需要管理员权限",
        HardwareCollectionState.PermissionRestricted => "采集状态：管理员权限下仍有部分状态无法读取",
        HardwareCollectionState.ComponentUnavailable => "采集状态：组件不可用（缺少必要组件）",
        HardwareCollectionState.QueryFailed => "采集状态：部分硬件信息查询失败",
        HardwareCollectionState.Failed => "采集状态：部分硬件信息采集失败",
        _ => "采集状态：尚未检测",
    };

    /// <summary>采集异常提示条的标题。</summary>
    public string CollectionFailureTitleText => ActiveFailureStatus switch
    {
        HardwareCollectionStatus.ComponentUnavailable => "采集组件不可用",
        HardwareCollectionStatus.QueryFailed => "部分硬件信息查询失败",
        HardwareCollectionStatus.Failed => "硬件信息采集失败",
        _ => string.Empty,
    };

    /// <summary>采集异常提示条的说明（只给分类原因与重试建议，不输出异常消息）。</summary>
    public string CollectionFailureHintText => ActiveFailureStatus switch
    {
        HardwareCollectionStatus.ComponentUnavailable =>
            "硬件信息采集所需的系统组件不可用（缺少必要组件或程序安装不完整），请检查安装完整性后点击“刷新”重试。",
        HardwareCollectionStatus.QueryFailed => BuildFailureFieldHint(
            "部分硬件信息暂时无法通过系统查询读取，可点击“刷新”重试。"),
        HardwareCollectionStatus.Failed => BuildFailureFieldHint(
            "部分硬件信息采集失败，可点击“刷新”重试。"),
        _ => string.Empty,
    };

    private HardwareCollectionStatus ActiveFailureStatus
    {
        get
        {
            if (_adminProbeFailure is { } probeFailure
                && HardwareCollectionStatusRules.IsFailure(probeFailure))
            {
                return probeFailure;
            }

            return HardwareCollectionStatusRules.FindFailureStatus(Report);
        }
    }

    private string BuildFailureFieldHint(string genericHint)
    {
        var fields = Report?.CollectionFailureFields;
        return fields is { Count: > 0 }
            ? $"以下项目未能读取：{string.Join("、", fields)}。{genericHint}"
            : genericHint;
    }

    /// <summary>
    /// 是否可以点击“申请权限”。已有报告处于 Denied 时即保持可用，
    /// 不因后台正在重新检测而长时间禁用；只有提权请求本身等待授权结果时才禁用。
    /// </summary>
    public bool CanRequestAdmin => PermissionState == HardwarePermissionState.Denied && !IsRequestingAdmin;

    /// <summary>权限警示条标题，按权限状态切换。</summary>
    public string PermissionTitleText => PermissionState switch
    {
        HardwarePermissionState.Denied => "部分安全状态需要管理员权限",
        HardwarePermissionState.Granted => "已获得管理员权限",
        _ => string.Empty,
    };

    /// <summary>权限状态的简明说明（与枚举一一对应，供页面顶部展示）。</summary>
    public string PermissionStateText => PermissionState switch
    {
        HardwarePermissionState.Denied => "管理员权限：需要授权",
        HardwarePermissionState.Granted => "管理员权限：已授权并重新采集",
        HardwarePermissionState.NotRequired => "管理员权限：无需授权",
        HardwarePermissionState.Unavailable => "管理员权限：采集异常，待重试",
        _ => "管理员权限：尚未检测",
    };

    /// <summary>权限提示文本，按权限状态列出受限字段。</summary>
    public string PermissionHintText
    {
        get
        {
            if (PermissionState != HardwarePermissionState.Denied || Report is null)
            {
                return string.Empty;
            }

            var fields = Report.PermissionDeniedFields;
            return fields.Count == 0
                ? "部分安全状态需要管理员权限才能读取。"
                : $"以下安全状态需要管理员权限才能读取：{string.Join("、", fields)}。";
        }
    }

    /// <summary>最近一次操作的状态文本（检测/申请权限的进度与结果）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>当前系统是否不是官方 Retail 渠道。</summary>
    public bool IsNonRetail => _isNonRetail;

    /// <summary>渠道文本，例如“Retail 渠道”或“Dev 渠道”。</summary>
    public string ChannelText => _channelText;

    /// <summary>检测时间文本。</summary>
    public string CapturedText => _capturedText;

    /// <summary>
    /// 执行一次普通权限探测。放到后台线程，不阻塞 UI。
    /// 若已有检测任务在进行，直接返回同一个任务：重复的 Loaded / 刷新不会启动第二份采集，
    /// 也不会出现调用方提前返回而真正的任务永远没人等待的情况。
    /// </summary>
    public Task DetectAsync()
    {
        if (_detectTask is { IsCompleted: false } running)
        {
            return running;
        }

        _detectTask = DetectCoreAsync();
        return _detectTask;
    }

    /// <summary>
    /// 硬件信息页加载入口（Loaded 调用）。
    ///   - 已处理过首次管理员许可，或用户未允许读取硬件信息：与原有行为一致，直接普通权限探测；
    ///   - 已允许读取且尚未处理首次许可：先通过 <paramref name="showAdminConsentAsync"/> 弹出许可弹窗
    ///     （返回 true 表示用户点「允许」），此时不启动普通 WMI/DXGI 探测：
    ///       · 允许 → 标记偏好已处理，直接发起 UAC 管理员只读采集并使用管理员报告展示；
    ///         UAC 被取消 / 提权失败 → 退回有限模式，以普通权限读取；
    ///       · 不允许 / 关闭弹窗 → 标记偏好已处理，以普通权限有限模式读取并提示进阶内容需要管理员权限。
    /// 使用独立单飞任务 _firstLoadTask：Loaded 与 OnNavigatedTo 重复触发只会等待同一个任务，
    /// 不会弹出第二个许可弹窗；进入管理员采集阶段后与 _probeTask 共用提权单飞。
    /// </summary>
    public Task EnsureLoadedAsync(Func<Task<bool>> showAdminConsentAsync)
    {
        ArgumentNullException.ThrowIfNull(showAdminConsentAsync);

        if (_firstLoadTask is { IsCompleted: false } running)
        {
            return running;
        }

        _firstLoadTask = EnsureLoadedCoreAsync(showAdminConsentAsync);
        return _firstLoadTask;
    }

    /// <summary>
    /// 根据当前许可偏好整理页面状态（导航进入时调用）：
    ///   - 许可已被关闭：清空旧报告、状态回到 Unknown 并给出提示，绝不展示旧数据；
    ///   - 许可仍开启：保留已有报告，由随后的 Loaded 检测按单飞规则刷新。
    /// </summary>
    public void RefreshFromPreferences()
    {
        var preferences = AppServices.Current.Preferences;
        // 仪表盘布局偏好只影响展示：导航进入时与偏好同步，不改动检测/权限/提示条状态。
        SyncDashboardLayoutFromPreferences(preferences.HardwareDashboardLayoutEnabled);
        if (!preferences.IsHardwareInfoAllowed)
        {
            ClearReport();
            StatusText = "尚未允许读取硬件信息，请在“设置”中重新开启并允许后再检测。";
            _firstLoadFlow = new HardwareFirstLoadFlow(false, preferences.HardwareAdminPromptHandled);
            RaiseLimitedDerivedProperties();
            return;
        }

        // 首次引导（弹窗 / UAC / 管理员采集）进行中：重复导航或 Loaded 不重置状态机，也不再次弹窗。
        if (_firstLoadTask is { IsCompleted: false })
        {
            return;
        }

        // 重新进入页面时按最新偏好决定：尚未处理 → 重新等待首次引导；已处理 → 保持现状自动普通探测。
        _firstLoadFlow = new HardwareFirstLoadFlow(true, preferences.HardwareAdminPromptHandled);
        RaiseLimitedDerivedProperties();
    }

    /// <summary>
    /// 申请管理员权限：触发 UAC，由已提权的助手进程执行只读硬件采集；
    /// 授权成功后重新做一次本地探测并与管理员结果合并，刷新界面。
    /// 用户取消 UAC、助手失败或超时时只更新状态文本，已有数据保留。
    /// 同一时刻只允许一次提权请求；重复调用返回同一个任务，授权等待标志一定在 finally 中清除。
    /// </summary>
    public Task RequestAdminProbeAsync()
    {
        if (_probeTask is { IsCompleted: false } running)
        {
            return running;
        }

        _probeTask = RequestAdminCoreAsync();
        return _probeTask;
    }

    /// <summary>
    /// 页面加载的完整流程：判断是否需要首次管理员许可引导，或在需要时回退到既有 DetectAsync。
    /// 所有异常只在内部兜底为状态提示，不向页面抛出。
    /// </summary>
    private async Task EnsureLoadedCoreAsync(Func<Task<bool>> showAdminConsentAsync)
    {
        var services = AppServices.Current;
        var preferences = services.Preferences;
        var flow = _firstLoadFlow
                   ??= new HardwareFirstLoadFlow(
                       preferences.IsHardwareInfoAllowed,
                       preferences.HardwareAdminPromptHandled);

        if (!preferences.IsHardwareInfoAllowed)
        {
            ClearReport();
            StatusText = "尚未允许读取硬件信息，请在“设置”中重新开启并允许后再检测。";
            return;
        }

        // 已处理过（或本次流程已越过 NeedsPrompt）：保持现状，Loaded 自动普通探测。
        if (flow.Phase != HardwareFirstLoadPhase.NeedsPrompt)
        {
            // 本次会话内已通过管理员权限直接读取成功：重复 Loaded 时保留管理员报告，
            // 不再启动普通探测把已取得的完整结果降级覆盖。
            if (flow.Phase == HardwareFirstLoadPhase.AdminCompleted && Report is not null)
            {
                return;
            }

            await DetectAsync();
            return;
        }

        // 首次：先弹窗询问。弹窗期间不启动任何 WMI / DXGI 探测，避免首屏慢。
        bool allowed;
        var promptFailed = false;
        try
        {
            allowed = await showAdminConsentAsync();
        }
        catch (Exception ex)
        {
            // 弹窗本身异常（例如 XamlRoot 不可用、已有其它对话框打开）：本次会话按未允许处理并提示，
            // 不让页面卡在空白或未处理状态；不持久化“已处理”，下次进入仍可再次询问。
            System.Diagnostics.Debug.WriteLine($"[Hardware] 首次管理员许可弹窗异常：{ex}");
            allowed = false;
            promptFailed = true;
        }

        if (allowed)
        {
            if (!flow.Allow())
            {
                return;
            }

            // 首次选择「允许」：标记偏好已处理，直接走管理员权限只读采集，不做慢的普通探测。
            // 与“申请权限”按钮共用 _probeTask 单飞，避免同一时刻发起两次 UAC。
            preferences.HardwareAdminPromptHandled = true;
            RaiseLimitedDerivedProperties();
            if (_probeTask is not { IsCompleted: false } runningProbe)
            {
                _probeTask = RunFirstAdminProbeAsync(flow);
                runningProbe = _probeTask;
            }

            await runningProbe;
            return;
        }

        if (!flow.Deny())
        {
            return;
        }

        // 首次选择「不允许」/关闭弹窗：标记已处理，直接普通权限有限模式读取。
        // 弹窗自身异常时只在本次会话内进入有限模式，不写入偏好，下次仍会询问。
        if (!promptFailed)
        {
            preferences.HardwareAdminPromptHandled = true;
        }

        StatusText = HardwareFirstLoadMessages.LimitedModeHint;
        RaiseLimitedDerivedProperties();
        await DetectAsync();
    }

    /// <summary>
    /// 首次许可选「允许」后的管理员只读采集（由 <see cref="_probeTask"/> 单飞承载，
    /// 与“申请权限”按钮共用同一任务槽）。
    /// 成功 → 直接以管理员报告展示并退出有限模式；UAC 取消 / 提权失败 → 有限模式，
    /// 保留已有普通结果或改走普通权限读取。
    /// </summary>
    private async Task RunFirstAdminProbeAsync(HardwareFirstLoadFlow flow)
    {
        var services = AppServices.Current;
        var needLimitedRead = false;
        try
        {
            IsRequestingAdmin = true;
            StatusText = HardwareFirstLoadMessages.AdminRequesting;

            var response = await Task.Run(() => services.ProbeHardwareElevated());

            if (response.Success && response.Hardware is not null)
            {
                var elevatedReport = response.Hardware.ToReport();
                if (elevatedReport.Groups.Count > 0)
                {
                    _adminProbeFailure = null;

                    // 先把管理员报告的显卡写入共享缓存，供显卡引导模块复用，无需再次探测。
                    services.CaptureAdminHardwareSnapshot(elevatedReport);

                    if (flow.AdminSucceeded())
                    {
                        RaiseLimitedDerivedProperties();
                    }

                    // 用户批准后直接使用管理员采集结果展示，不预先做普通探测。
                    ApplyReport(elevatedReport, adminGranted: true);
                    StatusText = HardwareFirstLoadMessages.AdminSucceeded;
                    return;
                }
            }

            // UAC 被取消、提权失败或没有有效管理员报告：有限模式提示，已有普通结果则保留。
            EnterLimitedAfterAdminFailure(flow, response.HardwareStatus);
            needLimitedRead = Report is null;
            if (!needLimitedRead)
            {
                // 已有普通权限结果：保留原报告，仅追加有限模式提示。
                StatusText = HardwareFirstLoadMessages.AdminFailedLimited;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Hardware] 首次管理员采集异常：{ex}");
            EnterLimitedAfterAdminFailure(flow, null);
            needLimitedRead = Report is null;
            if (!needLimitedRead)
            {
                StatusText = HardwareFirstLoadMessages.AdminFailedLimited;
            }
        }
        finally
        {
            IsRequestingAdmin = false;
        }

        if (needLimitedRead)
        {
            // 还没有任何普通结果：在提权忙碌标志复位后改走普通权限有限模式读取，
            // 检测完成后保留有限模式提示（rateLimited）。
            await RunLimitedDetectCoreAsync();
        }
    }

    /// <summary>管理员采集失败 / UAC 取消后切入有限模式，并提示进阶内容需要管理员权限。</summary>
    private void EnterLimitedAfterAdminFailure(HardwareFirstLoadFlow flow, string? hardwareStatus)
    {
        if (!flow.AdminFailedOrCancelled())
        {
            // 状态机已不处于管理员申请阶段（例如已被其它流程推进），不再回退成有限模式提示。
            return;
        }

        ApplyLimitedFailureStatus(hardwareStatus);
    }

    private void ApplyLimitedFailureStatus(string? hardwareStatus)
    {
        var failureStatus = HardwareCollectionStatusRules.Parse(hardwareStatus);
        if (HardwareCollectionStatusRules.IsFailure(failureStatus) && Report is null)
        {
            // 只有管理员侧明确回报组件/查询失败、且没有普通结果时，才记录采集异常状态供界面展示。
            _adminProbeFailure = failureStatus;
            PermissionState = HardwarePermissionState.Unavailable;
        }

        StatusText = HardwareFirstLoadMessages.AdminFailedLimited;
        RaiseLimitedDerivedProperties();
    }

    /// <summary>
    /// 首次管理员采集未拿到报告时的普通权限有限模式读取（与 _detectTask 单飞保持一致）。
    /// </summary>
    private Task RunLimitedDetectCoreAsync()
    {
        if (_detectTask is { IsCompleted: false } running)
        {
            return running;
        }

        _detectTask = DetectCoreAsync(preserveStatus: true, rateLimited: true);
        return _detectTask;
    }

    private async Task DetectCoreAsync()
    {
        await DetectCoreAsync(preserveStatus: false, rateLimited: false);
    }

    private async Task DetectCoreAsync(bool preserveStatus, bool rateLimited)
    {
        if (!AppServices.Current.Preferences.IsHardwareInfoAllowed)
        {
            // 用户已关闭硬件信息许可：不发起任何采集（ConsentGatedHardwareDetector 也会拦截），
            // 清空旧展示并给出提示；IsDetecting 从未置位，界面不会停在“正在检测硬件…”。
            ClearReport();
            StatusText = "尚未允许读取硬件信息，请在“设置”中重新开启并允许后再检测。";
            return;
        }

        // 管理员采集正在进行时，其结果会由提权流程合并刷新，这里不重复启动普通采集，也不占用忙碌标志。
        if (IsRequestingAdmin)
        {
            return;
        }

        var versionAtStart = _reportVersion;
        try
        {
            // 状态置位也纳入 try：即使属性变更通知出现异常，finally 仍能保证忙碌标志复位。
            IsDetecting = true;
            if (!preserveStatus && (!IsLimitedMode || rateLimited))
            {
                // 有限模式下保留提示文本，普通刷新（“刷新”按钮）同样不擦掉有限模式提示。
                StatusText = string.Empty;
            }

            var report = await Task.Run(() => AppServices.Current.HardwareInfo.GetReport());

            // 检测期间管理员采集已合并了更新的报告：本次普通采集已过时，丢弃结果但照常复位状态。
            if (versionAtStart != _reportVersion)
            {
                return;
            }

            ApplyReport(report, adminGranted: false);

            if (rateLimited)
            {
                // 有限模式：普通权限检测完成也不清掉有限模式提示。
                ApplyLimitedFailureStatus(null);
                return;
            }

            // 若此刻正处于提权等待中，普通检测结束不能清掉“正在申请管理员权限…”的进度提示。
            if (!IsRequestingAdmin && !preserveStatus)
            {
                StatusText = IsLimitedMode ? HardwareFirstLoadMessages.LimitedModeHint : string.Empty;
            }
        }
        catch (Exception ex)
        {
            // 任何意外都只更新状态文本，finally 仍会结束检测状态，界面不会卡在“正在检测硬件”。
            // 异常详情只写调试日志，页面只显示分类提示，不直接展示 Message。
            System.Diagnostics.Debug.WriteLine($"[Hardware] 检测异常：{ex}");
            var status = HardwareCollectionStatusRules.ClassifyException(ex);
            if (status is HardwareCollectionStatus.Unknown or HardwareCollectionStatus.Success)
            {
                status = HardwareCollectionStatus.Failed;
            }

            _adminProbeFailure = status;
            PermissionState = HardwarePermissionState.Unavailable;
            RaisePermissionDerivedProperties();
            StatusText = "检测硬件信息失败，可点击“刷新”重试。";
        }
        finally
        {
            IsDetecting = false;
        }
    }

    private void ClearReport()
    {
        _reportVersion++;
        _adminGranted = false;
        _adminProbeFailure = null;
        _channelText = string.Empty;
        _isNonRetail = false;
        _capturedText = string.Empty;
        Report = null;
        OnPropertyChanged(nameof(Groups));
        RaiseDashboardDerivedProperties();
        OnPropertyChanged(nameof(IsNonRetail));
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(CapturedText));
        PermissionState = HardwarePermissionState.Unknown;
        RaisePermissionDerivedProperties();
    }

    private async Task RequestAdminCoreAsync()
    {
        if (IsRequestingAdmin || PermissionState != HardwarePermissionState.Denied)
        {
            return;
        }

        try
        {
            // 状态置位也纳入 try：即使属性变更通知出现异常，finally 仍能保证授权等待标志复位。
            IsRequestingAdmin = true;
            StatusText = "正在申请管理员权限，请在系统弹窗中确认…";

            var response = await Task.Run(() => AppServices.Current.ProbeHardwareElevated());
            if (!response.Success || response.Hardware is null)
            {
                var failureStatus = HardwareCollectionStatusRules.Parse(response.HardwareStatus);
                if (HardwareCollectionStatusRules.IsFailure(failureStatus))
                {
                    _adminProbeFailure = failureStatus;
                    PermissionState = HardwarePermissionState.Unavailable;
                    RaisePermissionDerivedProperties();
                    StatusText = failureStatus switch
                    {
                        HardwareCollectionStatus.ComponentUnavailable =>
                            "管理员权限硬件采集失败：采集组件不可用，请检查程序安装完整性后重试。",
                        HardwareCollectionStatus.QueryFailed =>
                            "管理员权限硬件采集失败：系统查询不可用，可点击“刷新”重试。",
                        _ => "管理员权限硬件采集失败，可点击“刷新”重试。",
                    };
                }
                else
                {
                    // 不展示 response.Error（可能包含底层异常文本）；用户取消 UAC 等保持可重新申请。
                    StatusText = "未取得管理员权限或授权未完成，已显示的结果仍来自普通权限采集。";
                }

                return;
            }

            // 助手回传的是稳定的 JSON 传输载荷；在主进程还原为 HardwareReport 后再合并。
            var elevatedReport = response.Hardware.ToReport();
            if (elevatedReport.Groups.Count == 0)
            {
                StatusText = "已获得管理员权限，但未收到管理员采集结果。已显示的结果仍来自普通权限采集。";
                return;
            }

            // 管理员报告中的显卡写入共享缓存，供显卡引导模块复用，无需再次探测。
            AppServices.Current.CaptureAdminHardwareSnapshot(elevatedReport);

            // 授权成功：重新建立一次本地采集（新的 WMI 作用域/DXGI 读取），与管理员采集结果合并。
            HardwareReport fresh;
            try
            {
                fresh = await Task.Run(() => AppServices.Current.HardwareInfo.GetReport());
            }
            catch (Exception ex)
            {
                // 管理员报告已经拿到：本地重新采集失败不能把整次授权变成“申请权限失败”，
                // 直接展示管理员采集到的完整报告并说明本地刷新失败的原因。
                System.Diagnostics.Debug.WriteLine($"[Hardware] 授权后本地重新采集异常：{ex}");
                ApplyReport(elevatedReport, adminGranted: true);
                StatusText = "已获得管理员权限，但本地重新采集失败，已显示管理员采集结果，可点击“刷新”重试。";
                return;
            }

            _adminProbeFailure = null;
            var merged = HardwareReport.Merge(fresh, elevatedReport);
            ApplyReport(merged, adminGranted: true);

            StatusText = merged.HasCollectionFailure
                ? "已获得管理员权限并重新采集，但仍有项目采集失败，请查看上方提示并重试。"
                : merged.HasPermissionDenied
                    ? "已获得管理员权限并重新采集，但仍有字段未能读取。"
                    : "已获得管理员权限，硬件信息已重新采集并刷新。";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Hardware] 申请权限异常：{ex}");
            StatusText = "申请管理员权限时发生异常，请稍后重试。";
        }
        finally
        {
            IsRequestingAdmin = false;
        }
    }

    private void ApplyReport(HardwareReport report, bool adminGranted)
    {
        var channel = report.Find(HardwareReport.SystemKey)?.Fields
            .FirstOrDefault(f => string.Equals(f.Name, "发布渠道", StringComparison.Ordinal));

        _channelText = channel?.DisplayValue ?? string.Empty;
        _isNonRetail = channel is not null
                       && !channel.IsMissing
                       && !channel.Value.Contains("Retail 渠道", StringComparison.OrdinalIgnoreCase);
        _capturedText = $"检测于 {DateTimeOffset.Now:HH:mm:ss}";
        _adminGranted = adminGranted;
        _adminProbeFailure = null;

        if (adminGranted && _firstLoadFlow?.MarkAdminGranted() == true)
        {
            // 通过“申请权限”或后续管理员采集成功：退出有限模式，隐藏有限模式提示条。
            RaiseLimitedDerivedProperties();
        }

        // 版本号递增：让更早启动、尚未结束的普通检测在完成时识别自己已过时。
        _reportVersion++;

        // 先落定渠道状态再换报告，Groups 才会按最新状态生成。
        Report = report;

        // 即使报告内容与上次相同（record 值相等），也显式通知刷新时间、分组与权限派生属性。
        OnPropertyChanged(nameof(Groups));
        RaiseDashboardDerivedProperties();
        OnPropertyChanged(nameof(IsNonRetail));
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(CapturedText));

        // 先更新权限状态再检查报告内容：若状态先变，属性 setter 已通知全部派生属性；
        // 若状态未变但报告已换，也需要在此补发一次，保证按钮与警示条总是基于最新报告。
        var newState = HardwareCollectionStatusRules.DeterminePermissionState(report, adminGranted);
        if (PermissionState != newState)
        {
            PermissionState = newState;
        }
        else
        {
            RaisePermissionDerivedProperties();
        }
    }

    /// <summary>
    /// 选择仪表盘侧栏分区（overview 或分组键）并更新选中态；返回 false 表示分区键无效（忽略）。
    /// 只更新选中状态，不触发任何采集。
    /// </summary>
    public bool SelectDashboardSection(string key)
    {
        if (string.IsNullOrEmpty(key) || Array.IndexOf(DashboardSectionKeys, key) < 0)
        {
            return false;
        }

        if (!string.Equals(_selectedDashboardSectionKey, key, StringComparison.Ordinal))
        {
            _selectedDashboardSectionKey = key;
            OnPropertyChanged(nameof(SelectedDashboardSectionKey));
        }

        foreach (var item in DashboardNavItems)
        {
            item.IsSelected = string.Equals(item.Key, key, StringComparison.Ordinal);
        }

        return true;
    }

    /// <summary>
    /// 切换「仪表盘布局」：立即切换视图并写入偏好、给出一行独立反馈；
    /// 不调用检测/权限申请，不清空报告、状态文本或提示条状态，也不改变首次加载状态机。
    /// </summary>
    public void ToggleDashboardLayout()
    {
        var enabled = !_dashboardLayoutEnabled;
        _dashboardLayoutEnabled = enabled;
        AppServices.Current.Preferences.HardwareDashboardLayoutEnabled = enabled;

        OnPropertyChanged(nameof(IsDashboardLayoutEnabled));
        OnPropertyChanged(nameof(IsClassicLayoutEnabled));
        OnPropertyChanged(nameof(DashboardLayoutButtonText));
        DashboardLayoutFeedbackText = enabled ? "已切换为仪表盘布局" : "已切换为经典布局";
    }

    private static IReadOnlyList<HardwareDashboardNavItem> CreateDashboardNavItems()
        =>
        [
            new(DashboardOverviewKey, "概览", "\uE80F") { IsSelected = true },
            new(HardwareReport.SystemKey, "系统", "\uE7F8"),
            new(HardwareReport.ProcessorKey, "处理器", "\uE950"),
            new(HardwareReport.BoardKey, "主板", "\uE964"),
            new(HardwareReport.MemoryKey, "内存", "\uE964"),
            new(HardwareReport.DisplayKey, "显示", "\uE7F4"),
            new(HardwareReport.SecurityKey, "安全与虚拟化", "\uE72E"),
        ];

    private void SyncDashboardLayoutFromPreferences(bool enabled)
    {
        if (_dashboardLayoutEnabled == enabled)
        {
            return;
        }

        _dashboardLayoutEnabled = enabled;
        OnPropertyChanged(nameof(IsDashboardLayoutEnabled));
        OnPropertyChanged(nameof(IsClassicLayoutEnabled));
        OnPropertyChanged(nameof(DashboardLayoutButtonText));
    }

    /// <summary>统一通知仪表盘派生展示数据（KPI、图表、辅助事实、空态）。</summary>
    private void RaiseDashboardDerivedProperties()
    {
        OnPropertyChanged(nameof(IsDashboardEmpty));
        OnPropertyChanged(nameof(DashboardKpis));
        OnPropertyChanged(nameof(DashboardGroupProgress));
        OnPropertyChanged(nameof(DashboardSecurityBreakdown));
        OnPropertyChanged(nameof(DashboardFacts));
    }

    /// <summary>统一通知所有依赖权限状态的属性（x:Bind OneWay 依赖这些 PropertyChanged）。</summary>
    private void RaisePermissionDerivedProperties()
    {
        OnPropertyChanged(nameof(HasPermissionDenied));
        OnPropertyChanged(nameof(CanRequestAdmin));
        OnPropertyChanged(nameof(PermissionTitleText));
        OnPropertyChanged(nameof(PermissionStateText));
        OnPropertyChanged(nameof(PermissionHintText));
        OnPropertyChanged(nameof(CollectionState));
        OnPropertyChanged(nameof(CollectionStatusText));
        OnPropertyChanged(nameof(HasCollectionFailure));
        OnPropertyChanged(nameof(CollectionFailureTitleText));
        OnPropertyChanged(nameof(CollectionFailureHintText));
    }

    /// <summary>统一通知有限模式提示相关属性。</summary>
    private void RaiseLimitedDerivedProperties()
    {
        OnPropertyChanged(nameof(IsLimitedMode));
        OnPropertyChanged(nameof(LimitedModeTitleText));
        OnPropertyChanged(nameof(LimitedModeHintText));
    }

    /// <summary>
    /// 忙碌标志变化时统一通知：IsBusy、CanRequestAdmin，以及按任务要求一并重发的
    /// HasPermissionDenied / 提示文案派生属性，避免界面停留在旧状态。
    /// </summary>
    private void RaiseBusyDerivedProperties()
    {
        OnPropertyChanged(nameof(IsBusy));
        RaisePermissionDerivedProperties();
    }
}
