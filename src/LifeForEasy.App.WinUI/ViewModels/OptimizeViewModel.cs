using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Setup;
using LifeForEasy.Core.Tweaks;
using Microsoft.UI.Xaml;
using System.Collections.ObjectModel;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 优化功能的展示模型。负责分类平铺展示、折叠/禁用、勾选同步与执行。
/// 所有业务判断委托给 Core，这里只管状态搬运。
///
/// 与旧「初始化向导」的区别：
///   1. 它不再是首次启动才走的流程，而是常驻导航里的「优化功能」页；
///   2. 优化项不再分步点击，而是按标题分类整体平铺，可折叠；
///   3. 分类禁用只在 OOBE 流程中出现；
///   4. 深度进阶项默认不进入计划，必须由用户在设置里打开进阶开关，
///      打开后重新载入才会出现（<see cref="Reload"/>）；
///   5. 展示哪些安全分类由 OOBE「感兴趣的内容」决定；设置里的
///      「启用未在标签页点击感兴趣的内容」会忽略标签选择展示全部安全分类。
/// </summary>
public sealed class OptimizeViewModel : ObservableObject
{
    private readonly ObservableCollection<OptimizeStepViewModel> _steps = [];
    private readonly List<CategoryTagViewModel> _tags = [];
    private bool _isRunning;
    private string _statusText = string.Empty;
    private Guid _lastSnapshotId;
    private bool _hasRun;
    private bool _isAdvancedEnabled;
    private bool _isOobe;

    public OptimizeViewModel()
    {
        _ = InitializeTags();
        SyncTagsFromPreferences();
        Plan = BuildPlan();
        foreach (var group in Plan.Groups)
        {
            _steps.Add(new OptimizeStepViewModel(group));
        }
        Subscribe();
    }

    /// <summary>优化计划。切换进阶开关或设置变化后会被整体替换。</summary>
    public SetupPlan Plan { get; private set; }

    /// <summary>全部可见分类（已按兴趣标签/设置过滤），整体平铺展示。</summary>
    public IReadOnlyList<OptimizeStepViewModel> Steps => _steps;

    /// <summary>没有可展示分类时的空状态可见性。</summary>
    public Visibility EmptyHintVisibility
        => _steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>空态是否应被抑制：用户主动取消全部标签时不提示任何旧文案。</summary>
    public bool AllTagsDeselected => _tags.Count > 0 && _tags.All(t => !t.IsSelected);

    /// <summary>优化功能页顶部的可选分类标签。默认全选，可取消。</summary>
    public IReadOnlyList<CategoryTagViewModel> Tags => _tags;

    /// <summary>至少选中一个标签时才有可展示的配置项。</summary>
    public bool HasSelectedTags => _tags.Any(t => t.IsSelected);

    /// <summary>用户切换分类标签后：保存排除列表并重建计划。</summary>
    public void SetTagSelected(CategoryTagViewModel tag)
    {
        var excluded = _tags.Where(t => !t.IsSelected).Select(t => t.CategoryId).ToList();
        AppServices.Current.Preferences.ExcludedCategories = excluded;
        Reload();
    }

    /// <summary>磁贴展示的扁平配置项列表（不含被 OOBE 禁用的分类）。</summary>
    public IReadOnlyList<TweakOptionViewModel> TileOptions
        => ActiveSteps.SelectMany(s => s.Options).ToList();

    /// <summary>是否处于 OOBE 流程中。禁用功能仅在此期间可用。</summary>
    public bool IsOobe
    {
        get => _isOobe;
        private set
        {
            if (SetField(ref _isOobe, value))
            {
                foreach (var step in _steps)
                {
                    step.IsOobe = value;
                }

                OnPropertyChanged(nameof(OobeDisableVisibility));
                OnPropertyChanged(nameof(AdvancedHintVisibility));
            }
        }
    }

    /// <summary>OOBE 禁用开关的可见性。</summary>
    public Visibility OobeDisableVisibility => IsOobe ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>深度进阶开关当前是否打开。</summary>
    public bool IsAdvancedEnabled
    {
        get => _isAdvancedEnabled;
        private set
        {
            if (SetField(ref _isAdvancedEnabled, value))
            {
                OnPropertyChanged(nameof(AdvancedHintVisibility));
                OnPropertyChanged(nameof(AdvancedHintText));
            }
        }
    }

    /// <summary>深度进阶关闭时是否显示提示条。</summary>
    public Visibility AdvancedHintVisibility
        => IsAdvancedEnabled ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>进阶开关说明。</summary>
    public string AdvancedHintText => IsAdvancedEnabled
        ? "深度进阶已开启：下方可能出现需要管理员权限的系统级项，请逐项确认。"
        : "深度进阶功能未开启。把它打开后，这里才会出现需要管理员权限的系统级项。";

    /// <summary>已勾选总数（不含 OOBE 中被禁用的分类）。</summary>
    public int TotalSelected => ActiveSteps.Sum(s => s.SelectedCount);

    /// <summary>已勾选文本。</summary>
    public string TotalSelectedText => TotalSelected == 0
        ? "尚未勾选任何项目"
        : $"已勾选 {TotalSelected} 项";

    /// <summary>是否存在需要管理员权限的可见项（用于提示会弹 UAC）。</summary>
    public bool NeedsElevation => ActiveSteps
        .SelectMany(s => s.Options)
        .Any(o => o.IsDeep);

    /// <summary>
    /// 深度项的提权说明。如实反映当前权限状态，
    /// 让用户能判断"为什么没弹 UAC"。
    /// </summary>
    public string ElevationHintText
    {
        get
        {
            var services = AppServices.Current;
            return LifeForEasy.Core.Elevation.ElevationDiagnostics.DescribeEnvironment(
                services.ElevatedLauncher.HelperAvailable);
        }
    }

    /// <summary>是否正在执行。</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetField(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(CanApply));
            }
        }
    }

    /// <summary>是否可以执行。</summary>
    public bool CanApply => !IsRunning && TotalSelected > 0;

    /// <summary>状态文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>是否已经执行过。</summary>
    public bool HasRun
    {
        get => _hasRun;
        private set
        {
            if (SetField(ref _hasRun, value))
            {
                OnPropertyChanged(nameof(CanRollback));
            }
        }
    }

    /// <summary>是否可以回滚。</summary>
    public bool CanRollback => !IsRunning && HasRun && _lastSnapshotId != Guid.Empty;

    private IEnumerable<OptimizeStepViewModel> ActiveSteps => _steps.Where(s => s.IsActive);

    /// <summary>
    /// 设置是否处于 OOBE 流程。由 MainWindow 在首次启动流程中打开，
    /// 用户从左侧导航进入其它功能页时自动关闭。
    /// </summary>
    public void SetOobeMode(bool isOobe)
    {
        if (IsOobe == isOobe)
        {
            return;
        }

        IsOobe = isOobe;

        if (!isOobe)
        {
            // 离开 OOBE 后禁用状态全部退出，分类恢复可勾选。
            foreach (var step in _steps)
            {
                step.IsDisabledByOobe = false;
            }

            SyncSelection();
        }
    }

    /// <summary>
    /// 按当前设置重新构建计划。用户从设置页返回或导航到本页时调用，
    /// 兴趣标签、复选框与进阶开关变化后会整体重建。
    /// </summary>
    public void Reload()
    {
        var services = AppServices.Current;
        var preferences = services.Preferences;

        // OOBE 的「感兴趣的内容」会直接写 ExcludedCategories，而 _tags 在页面构造时
        // 就已初始化。这里按最新偏好同步标签选中态，避免兴趣弹窗一个标签都没选时，
        // 默认优化功能仍把分类标签全部打开。
        SyncTagsFromPreferences();

        // 优化功能页直接展示可选分类标签，默认全选，用户取消的标签不展示对应分类。
        var categories = _tags
            .Where(t => t.IsSelected)
            .Select(t => t.CategoryId)
            .ToList();

        // 见 BuildPlan：选零个标签时构造空计划，不因 includeAdvanced 放开深度项。
        Plan = categories.Count == 0
            ? new SetupPlan([])
            : SetupPlanBuilder.Build(
                services.Catalog,
                services.Engine.DetectAll(),
                preferences.IsOptimizeAdvancedEnabled,
                categories);

        var previousDisabled = _steps
            .Where(s => s.IsDisabledByOobe)
            .Select(s => s.CategoryId)
            .ToHashSet(StringComparer.Ordinal);

        var newSteps = Plan.Groups.Select(g => new OptimizeStepViewModel(g)).ToList();
        foreach (var step in newSteps)
        {
            step.IsOobe = IsOobe;
            step.IsDisabledByOobe = IsOobe && previousDisabled.Contains(step.CategoryId);
        }

        // 就地更新同一个集合：ItemsRepeater 订阅集合变更，
        // 点击分类标签重建计划时不会因整表替换出现空白。
        _steps.Clear();
        foreach (var step in newSteps)
        {
            _steps.Add(step);
        }

        Subscribe();

        IsAdvancedEnabled = preferences.IsOptimizeAdvancedEnabled;

        OnPropertyChanged(nameof(Plan));
        OnPropertyChanged(nameof(Steps));
        OnPropertyChanged(nameof(TileOptions));
        OnPropertyChanged(nameof(IsAdvancedEnabled));
        OnPropertyChanged(nameof(AdvancedHintVisibility));
        OnPropertyChanged(nameof(AdvancedHintText));
        OnPropertyChanged(nameof(NeedsElevation));
        OnPropertyChanged(nameof(TotalSelected));
        OnPropertyChanged(nameof(TotalSelectedText));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanRollback));
        OnPropertyChanged(nameof(EmptyHintVisibility));
        OnPropertyChanged(nameof(HasSelectedTags));
    }

    /// <summary>执行已勾选的变更。</summary>
    public async Task ApplyAsync()
    {
        SyncSelection();
        var selected = CollectSelectedIds();
        if (selected.Count == 0 || IsRunning)
        {
            return;
        }

        IsRunning = true;
        StatusText = "正在应用…";
        try
        {
            var report = await Task.Run(() =>
                AppServices.Current.Engine.Apply(selected, "optimize"));

            _lastSnapshotId = report.SnapshotId;
            HasRun = report.AllSucceeded;

            StatusText = report.AllSucceeded
                ? $"已完成 {report.Results.Count} 项"
                : $"完成 {report.Results.Count - report.FailureCount} 项，失败 {report.FailureCount} 项";

            if (report.FailureCount > 0)
            {
                var firstFailure = report.Results.First(r => !r.Success);
                StatusText += $"：{firstFailure.Message}";
            }

            OnPropertyChanged(nameof(CanRollback));

            // 应用后必须重新检测，否则界面仍显示执行前的"当前值"。
            RefreshStates();
        }
        catch (Exception ex)
        {
            StatusText = $"执行失败：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>回滚最近一次执行。</summary>
    public async Task RollbackAsync()
    {
        if (_lastSnapshotId == Guid.Empty || IsRunning)
        {
            return;
        }

        IsRunning = true;
        StatusText = "正在还原…";
        try
        {
            var report = await Task.Run(() =>
                AppServices.Current.Engine.Revert(_lastSnapshotId));

            StatusText = report.AllSucceeded
                ? ResourceHelper.Get("Result.Rollback")
                : $"还原 {report.Results.Count - report.FailureCount} 项，失败 {report.FailureCount} 项";

            HasRun = !report.AllSucceeded;

            // 回滚后同样需要刷新，界面才能反映真实状态。
            RefreshStates();
        }
        catch (Exception ex)
        {
            StatusText = $"还原失败：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>
    /// 重新检测全部配置项并刷新每个选项的当前值。
    /// 应用与回滚后都要调用，保证界面与实际系统状态一致。
    /// </summary>
    public void RefreshStates()
    {
        var states = AppServices.Current.Engine.DetectAll();

        foreach (var step in _steps)
        {
            foreach (var option in step.Options)
            {
                if (states.TryGetValue(option.Id, out var state))
                {
                    option.UpdateState(state);
                }
            }
        }

        OnPropertyChanged(nameof(TotalSelected));
        OnPropertyChanged(nameof(TotalSelectedText));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanRollback));
    }

    private SetupPlan BuildPlan()
    {
        var services = AppServices.Current;
        var preferences = services.Preferences;
        IsAdvancedEnabled = preferences.IsOptimizeAdvancedEnabled;

        var categories = InitializeTags()
            .Where(t => t.IsSelected)
            .Select(t => t.CategoryId)
            .ToList();

        var states = services.Engine.DetectAll();
        // 空集合表示「没有任何分类」，SetupPlanBuilder 仍会纳入深度系统项
        // （兴趣只过滤安全分类）。这里显式构造空计划，保证默认优化功能
        // 不打开任何标签，即使进阶开关已开启也不放开深度项。
        return categories.Count == 0
            ? new SetupPlan([])
            : SetupPlanBuilder.Build(services.Catalog, states, IsAdvancedEnabled, categories);
    }

    private List<CategoryTagViewModel> InitializeTags()
    {
        if (_tags.Count > 0)
        {
            return _tags;
        }

        var excluded = AppServices.Current.Preferences.ExcludedCategories
            .ToHashSet(StringComparer.Ordinal);

        foreach (var step in SetupSteps.All.Where(s => !s.IsAdvanced).OrderBy(s => s.Order))
        {
            _tags.Add(new CategoryTagViewModel(
                step.CategoryId,
                ResolveTitle(step),
                CategoryTags.EmojiFor(step.CategoryId),
                !excluded.Contains(step.CategoryId)));
        }

        return _tags;
    }

    private void Subscribe()
    {
        foreach (var step in _steps)
        {
            step.DisabledChanged += OnStepDisabledChanged;
            foreach (var option in step.Options)
            {
                option.SelectionChanged += OnOptionSelectionChanged;
            }
        }
    }

    private void OnStepDisabledChanged(object? sender, EventArgs e) => SyncSelection();

    private void OnOptionSelectionChanged(object? sender, EventArgs e) => SyncSelection();

    private void SyncSelection()
    {
        // 只把「可见且未禁用」分类的勾选同步到计划；
        // 禁用分类不参与执行。
        foreach (var step in _steps)
        {
            var active = step.IsActive;
            foreach (var option in step.Options)
            {
                Plan.SetSelected(option.Id, active && option.IsSelected);
            }
        }

        OnPropertyChanged(nameof(TotalSelected));
        OnPropertyChanged(nameof(TotalSelectedText));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(NeedsElevation));
    }

    private List<string> CollectSelectedIds()
    {
        var ids = new List<string>();
        foreach (var step in ActiveSteps)
        {
            ids.AddRange(step.Options.Where(o => o.IsSelected).Select(o => o.Id));
        }

        return ids;
    }

    private static string ResolveTitle(SetupStep step)
    {
        var text = ResourceHelper.Get(step.TitleKey);
        return string.Equals(text, step.TitleKey, StringComparison.Ordinal)
            ? StepTexts.Title(step.CategoryId)
            : text;
    }

    /// <summary>按持久化的排除列表同步标签选中态，让 OOBE 的选择在默认优化功能里生效。</summary>
    private void SyncTagsFromPreferences()
    {
        var excluded = AppServices.Current.Preferences.ExcludedCategories
            .ToHashSet(StringComparer.Ordinal);

        foreach (var tag in _tags)
        {
            tag.IsSelected = !excluded.Contains(tag.CategoryId);
        }

        OnPropertyChanged(nameof(Tags));
        OnPropertyChanged(nameof(HasSelectedTags));
        OnPropertyChanged(nameof(AllTagsDeselected));
    }
}
