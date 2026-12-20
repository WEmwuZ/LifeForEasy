using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Setup;
using LifeForEasy.Core.Tweaks;
using Microsoft.UI.Xaml;
using System.Collections.ObjectModel;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 优化功能的展示模型。负责分类平铺展示、分类标签过滤、磁贴执行与还原、
/// 收藏与隐藏。所有业务判断委托给 Core，这里只管状态搬运。
///
/// 与旧版本的区别：
///   1. 不再提供全局「应用更改 / 全部还原」按钮；
///   2. 每个磁贴确认后直接执行或还原该项（需要管理员权限的项由引擎先申请提权）；
///   3. 磁贴支持收藏（排在前面并显示星标）与隐藏（在设置页重新显示）；
///   4. 展示哪些分类由 OOBE「感兴趣的内容」决定；设置里的
///      「启用未在标签页点击感兴趣的内容」会忽略标签选择展示全部安全分类。
/// </summary>
public sealed class OptimizeViewModel : ObservableObject
{
    private readonly ObservableCollection<OptimizeStepViewModel> _steps = [];
    private readonly List<CategoryTagViewModel> _tags = [];
    private bool _isRunning;
    private string _statusText = string.Empty;
    private bool _isAdvancedEnabled;
    private bool _isOobe;
    private OptimizeStyle _selectedStyle = OptimizeStyle.Simple;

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
        => TileOptions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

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

    /// <summary>
    /// 磁贴展示的扁平配置项列表。已隐藏的磁贴不出现；收藏的磁贴排在前面。
    /// </summary>
    public IReadOnlyList<TweakOptionViewModel> TileOptions
        => ActiveSteps
            .SelectMany(s => s.Options)
            .Where(o => !o.IsHidden)
            .OrderByDescending(o => o.IsFavorite)
            .ToList();

    /// <summary>页头右侧的可见磁贴数量文本。</summary>
    public string TotalVisibleText
    {
        get
        {
            var count = TileOptions.Count;
            return count == 0 ? "暂无可见磁贴" : $"共 {count} 个磁贴";
        }
    }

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

    /// <summary>是否正在执行。</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set => SetField(ref _isRunning, value);
    }

    /// <summary>状态文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>页面层兜底用的状态文本写入入口（不改变执行状态）。</summary>
    public void SetStatus(string message) => StatusText = message ?? string.Empty;

    /// <summary>可选优化风格（右上角下拉菜单数据源）。</summary>
    public IReadOnlyList<OptimizeStyleDefinition> Styles => OptimizeStyles.All;

    /// <summary>当前选中的优化风格。</summary>
    public OptimizeStyle SelectedStyle
    {
        get => _selectedStyle;
        private set
        {
            if (SetField(ref _selectedStyle, value))
            {
                OnPropertyChanged(nameof(SelectedStyleText));
            }
        }
    }

    /// <summary>当前风格展示名（下拉按钮文案）。</summary>
    public string SelectedStyleText => OptimizeStyles.Get(SelectedStyle).DisplayName;

    /// <summary>优化风格相关按钮的可见性：默认隐藏，仅开发者开启“显示优化风格功能”后显示。</summary>
    public Visibility StyleFeaturesVisibility
        => AppServices.Current.Preferences.DeveloperShowOptimizeStyle
            ? Visibility.Visible
            : Visibility.Collapsed;

    /// <summary>切换优化风格（只改选择不执行）。</summary>
    public void SelectStyle(OptimizeStyle style)
    {
        if (!Enum.IsDefined(style))
        {
            return;
        }

        SelectedStyle = style;
    }

    /// <summary>该风格在当前配置项目录中可执行的配置项 Id（保持定义顺序）。</summary>
    public IReadOnlyList<string> GetStyleTweakIds(OptimizeStyle style)
        => OptimizeStyles.Get(style).TweakIds
            .Where(id => AppServices.Current.Catalog.Find(id) is not null)
            .ToList();

    /// <summary>确认窗口正文：“即将执行以下优化：XXXX”。</summary>
    public string BuildStyleConfirmMessage(OptimizeStyle style)
    {
        var names = GetStyleTweakIds(style).Select(TweakTexts.Name).ToList();
        return names.Count == 0
            ? "即将执行以下优化：（当前风格暂无可执行的优化项）"
            : $"即将执行以下优化：{string.Join("、", names)}";
    }

    /// <summary>
    /// 按所选风格批量执行（仅在用户于确认窗口点「允许」后调用）。
    /// 与逐磁贴执行一致：走提权助手写注册表并保存快照，可逐项还原。
    /// </summary>
    public async Task ExecuteStyleAsync(OptimizeStyle style)
    {
        if (IsRunning)
        {
            return;
        }

        var definition = OptimizeStyles.Get(style);
        var ids = GetStyleTweakIds(style);
        if (ids.Count == 0)
        {
            StatusText = $"「{definition.DisplayName}」没有可执行的优化项。";
            return;
        }

        IsRunning = true;
        StatusText = $"正在申请管理员权限并按「{definition.DisplayName}」执行 {ids.Count} 项优化…";
        try
        {
            var report = await Task.Run(
                () => AppServices.Current.Engine.ApplyWithElevation(ids, $"optimize-style:{definition.Style}"));

            if (report.AllSucceeded)
            {
                StatusText = $"已按「{definition.DisplayName}」执行 {report.Results.Count} 项优化。";
            }
            else
            {
                var firstFailure = report.Results.FirstOrDefault(r => !r.Success);
                StatusText = $"按「{definition.DisplayName}」执行失败：{firstFailure?.Message ?? "未知原因"}";
            }

            RefreshStates();
        }
        catch (Exception ex)
        {
            StatusText = $"按「{definition.DisplayName}」执行失败：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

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
        OnPropertyChanged(nameof(TotalVisibleText));
        OnPropertyChanged(nameof(IsAdvancedEnabled));
        OnPropertyChanged(nameof(AdvancedHintVisibility));
        OnPropertyChanged(nameof(AdvancedHintText));
        OnPropertyChanged(nameof(EmptyHintVisibility));
        OnPropertyChanged(nameof(HasSelectedTags));
        OnPropertyChanged(nameof(StyleFeaturesVisibility));
    }

    /// <summary>
    /// 执行单个磁贴对应的配置项。默认优化项与深度项的注册表写入、
    /// 快照落库都在同一个已提权的提权助手进程内完成，主进程不写库。
    /// 例外：无注册表绑定的非提权委托式项属于一次性用户态操作，
    /// 不申请管理员权限、不显示提权提示，直接走用户态 Apply。
    /// </summary>
    public async Task ExecuteTileAsync(TweakOptionViewModel option)
    {
        ArgumentNullException.ThrowIfNull(option);
        if (IsRunning || option.IsHidden)
        {
            return;
        }

        var isInstant = option.IsInstantAction;
        IsRunning = true;
        StatusText = isInstant
            ? $"正在打开「{option.Name}」…"
            : $"正在申请管理员权限并执行「{option.Name}」…";
        try
        {
            var report = await Task.Run(() =>
                isInstant
                    ? AppServices.Current.Engine.Apply([option.Id], "optimize-tile")
                    : AppServices.Current.Engine.ApplyWithElevation([option.Id], "optimize-tile"));

            if (report.AllSucceeded)
            {
                // 委托式项成功时使用委托返回的提示，其余保持通用文案。
                StatusText = isInstant
                    ? report.Results.FirstOrDefault()?.Message ?? $"已执行「{option.Name}」"
                    : $"已执行「{option.Name}」";
            }
            else
            {
                var firstFailure = report.Results.FirstOrDefault(r => !r.Success);
                StatusText = $"执行「{option.Name}」失败：{firstFailure?.Message ?? "未知原因"}";
            }

            // 一次性操作没有系统状态变化，刷新状态时不能覆盖掉刚显示的“已打开”提示。
            var status = StatusText;
            RefreshStates();
            if (isInstant)
            {
                StatusText = status;
            }
        }
        catch (Exception ex)
        {
            StatusText = $"执行「{option.Name}」失败：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>
    /// 还原单个磁贴最近一次尚未回滚的执行。
    /// 与执行一致：先申请管理员权限，授权成功后才还原。
    /// </summary>
    public async Task RevertTileAsync(TweakOptionViewModel option)
    {
        ArgumentNullException.ThrowIfNull(option);
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;
        StatusText = $"正在申请管理员权限并还原「{option.Name}」…";
        try
        {
            var report = await Task.Run(() =>
                AppServices.Current.Engine.RevertLatestWithElevation(option.Id));

            if (report.AllSucceeded)
            {
                StatusText = $"已还原「{option.Name}」";
            }
            else
            {
                var firstFailure = report.Results.FirstOrDefault(r => !r.Success);
                StatusText = $"还原「{option.Name}」失败：{firstFailure?.Message ?? "未知原因"}";
            }

            RefreshStates();
        }
        catch (Exception ex)
        {
            StatusText = $"还原「{option.Name}」失败：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }

    /// <summary>是否存在该项可还原的快照记录（用于决定磁贴确认后的操作）。</summary>
    public bool CanRevert(string tweakId)
        => AppServices.Current.SnapshotStore.All().Any(snapshot =>
            snapshot.Entries.Any(entry =>
                string.Equals(entry.TweakId, tweakId, StringComparison.Ordinal) && !entry.IsReverted));

    /// <summary>切换收藏状态并持久化；收藏项会移动到磁贴列表前面。</summary>
    public void ToggleFavorite(TweakOptionViewModel option)
    {
        ArgumentNullException.ThrowIfNull(option);

        var preferences = AppServices.Current.Preferences;
        var favorites = preferences.FavoriteTweaks.ToList();

        if (favorites.RemoveAll(id => string.Equals(id, option.Id, StringComparison.Ordinal)) == 0)
        {
            favorites.Add(option.Id);
        }

        preferences.FavoriteTweaks = favorites;
        option.IsFavorite = !option.IsFavorite;
        OnPropertyChanged(nameof(TileOptions));
    }

    /// <summary>隐藏磁贴并持久化；隐藏项可在设置页重新显示。</summary>
    public void HideTile(TweakOptionViewModel option)
    {
        ArgumentNullException.ThrowIfNull(option);

        var preferences = AppServices.Current.Preferences;
        var hidden = preferences.HiddenTweaks.ToList();
        if (!hidden.Contains(option.Id, StringComparer.Ordinal))
        {
            hidden.Add(option.Id);
            preferences.HiddenTweaks = hidden;
        }

        option.IsHidden = true;
        OnPropertyChanged(nameof(TileOptions));
        OnPropertyChanged(nameof(EmptyHintVisibility));
        OnPropertyChanged(nameof(TotalVisibleText));
    }

    /// <summary>
    /// 重新检测全部配置项并刷新每个选项的当前值。
    /// 执行与还原后都要调用，保证界面与实际系统状态一致。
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
        }
    }

    private void OnStepDisabledChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(TileOptions));
        OnPropertyChanged(nameof(TotalVisibleText));
        OnPropertyChanged(nameof(EmptyHintVisibility));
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
