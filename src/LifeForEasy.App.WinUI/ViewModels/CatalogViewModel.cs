using System.ComponentModel;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Elevation;
using Microsoft.UI.Dispatching;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 软件目录展示模型。
///
/// 合规约束（重要，改动前请读）：
///   - 只做导航，绝不托管或分发安装包；
///   - winget 命令只以文本形式提供，由用户自行复制到终端执行；
///   - 本模块默认关闭，用户需在设置中主动启用。
///
/// 用户态可用性（BUG-3 / BUG-4）：
///   - 打开 / 授权重试的状态机在 Core 的 <see cref="CatalogNavigationCoordinator"/>，这里只做状态搬运；
///   - 列表在构造时按当前分类物化，筛选或状态变化不会重建集合，页面滚动位置保持不变；
///   - 授权确认在后台线程执行（会阻塞等待 UAC），结果通过 SynchronizationContext 回到 UI 线程；
///   - 提权助手只做“是否同意授权”的确认，不在提权进程中启动任何浏览器或商店。
/// </summary>
public sealed class CatalogViewModel : ObservableObject
{
    private readonly CatalogNavigationCoordinator _navigation;
    private readonly Dictionary<string, CatalogItemViewModel> _itemsById;
    private readonly SynchronizationContext? _uiContext;
    private readonly DispatcherQueue? _uiDispatcher;
    private string _selectedCategory = "全部";
    private string _statusText = string.Empty;
    private IReadOnlyList<CatalogItemViewModel> _filteredItems;
    private string _itemCountText = string.Empty;
    private bool _isTileStyleEnabled;
    private IReadOnlyList<CatalogItemViewModel> _visibleTileItems = [];
    private string _hiddenCountText = string.Empty;

    public CatalogViewModel()
        : this(CreateDefaultLauncher(), CreateDefaultPermissionRequest())
    {
    }

    /// <summary>
    /// 可注入启动器与授权器的构造（供测试或诊断使用）；默认构造走真实系统外壳与提权通道。
    /// </summary>
    public CatalogViewModel(
        Func<CatalogRetryTarget, CatalogLaunchAttempt> open,
        Func<Task<CatalogPermissionGrant>> requestPermission,
        CatalogLoadResult? data = null,
        Func<bool>? isAlreadyElevated = null)
    {
        Data = data ?? AppServices.Current.Content.Catalog;
        _uiContext = SynchronizationContext.Current;
        _uiDispatcher = DispatcherQueue.GetForCurrentThread();
        _itemsById = new Dictionary<string, CatalogItemViewModel>(StringComparer.Ordinal);

        // 每个条目只创建一次展示模型，筛选或属性通知时都不重建列表。
        foreach (var item in Data.Items)
        {
            if (!_itemsById.ContainsKey(item.Id))
            {
                _itemsById[item.Id] = new CatalogItemViewModel(this, item);
            }
        }

        _selectedCategory = "全部";
        _filteredItems = MaterializeFilteredItems();
        _itemCountText = $"{_filteredItems.Count} 项";

        _navigation = new CatalogNavigationCoordinator(
            open,
            requestPermission,
            isAlreadyElevated ?? ElevationDiagnostics.IsCurrentProcessElevated);
        _navigation.Changed += OnNavigationChanged;
        _statusText = _navigation.StatusText;

        // 软件导航磁贴样式：开关与收藏/隐藏偏好独立于优化功能磁贴，避免两个模块互相影响。
        var tilePreferences = AppServices.Current.Preferences;
        _isTileStyleEnabled = tilePreferences.CatalogTileStyleEnabled;
        RefreshTileItems();
    }

    private static Func<CatalogRetryTarget, CatalogLaunchAttempt> CreateDefaultLauncher()
        => target =>
        {
            var result = SystemUriLauncher.Launch(target.PrimaryUrl, target.StoreWebFallbackUrl);
            return ToAttempt(result, target);
        };

    private static Func<Task<CatalogPermissionGrant>> CreateDefaultPermissionRequest()
        => async () =>
        {
            if (ElevationDiagnostics.IsCurrentProcessElevated())
            {
                return CatalogPermissionGrant.Granted;
            }

            // 只复用“仅授权确认、不写注册表、不携带变更”的既有请求；
            // 授权成功后由本进程回到普通桌面路径重试，不在提权助手中打开任何链接。
            var launcher = AppServices.Current.ElevatedLauncher;
            var response = await Task.Run(() => launcher.Execute(new ElevatedRequest(
                HandshakeValidator.CreateNonce(),
                [],
                ElevatedRequest.AuthorizeOperation))).ConfigureAwait(true);
            return CatalogPermissionOutcome.FromResponse(response);
        };

    private static CatalogLaunchAttempt ToAttempt(SystemUriLaunchResult result, CatalogRetryTarget target)
    {
        var route = result.Method switch
        {
            SystemUriLaunchMethod.ShellExecute => CatalogLaunchRoute.ShellExecute,
            SystemUriLaunchMethod.ExplorerFallback => CatalogLaunchRoute.Explorer,
            SystemUriLaunchMethod.StoreWebFallback => CatalogLaunchRoute.StoreWebFallback,
            SystemUriLaunchMethod.NormalUserShell => CatalogLaunchRoute.NormalUserShell,
            _ => CatalogLaunchRoute.None,
        };

        var url = string.IsNullOrWhiteSpace(result.TargetUrl) ? target.PrimaryUrl : result.TargetUrl;
        var failureKind = result.FailureKind == CatalogLaunchFailureKind.None && !result.Succeeded
            ? CatalogLaunchFailureKind.LaunchFailed
            : result.FailureKind;
        return new CatalogLaunchAttempt(
            result.Succeeded,
            route,
            url,
            failureKind,
            result.ElevatedEdgeConflict);
    }

    /// <summary>加载结果。</summary>
    public CatalogLoadResult Data { get; }

    /// <summary>是否有内容。</summary>
    public bool HasItems => Data.HasItems;

    /// <summary>加载错误文本，无错误时为空。</summary>
    public string LoadErrorText => Data.Errors.Count == 0
        ? string.Empty
        : string.Join("；", Data.Errors);

    /// <summary>是否有加载错误。</summary>
    public bool HasLoadError => Data.Errors.Count > 0;

    /// <summary>全部分类，含"全部"。</summary>
    public IReadOnlyList<string> Categories
        => ["全部", .. Data.Categories];

    /// <summary>当前选中分类。</summary>
    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetField(ref _selectedCategory, value))
            {
                _filteredItems = MaterializeFilteredItems();
                _itemCountText = $"{_filteredItems.Count} 项";
                RefreshTileItems();
                OnPropertyChanged(nameof(VisibleTileItems));
                OnPropertyChanged(nameof(HasNoVisibleTiles));
                OnPropertyChanged(nameof(SelectedTileCountText));
                OnPropertyChanged(nameof(FilteredItems));
                OnPropertyChanged(nameof(ItemCountText));
            }
        }
    }

    /// <summary>按当前分类过滤后的条目。只在构造或分类切换时替换，不因打开 / 权限状态变化而重建。</summary>
    public IReadOnlyList<CatalogItemViewModel> FilteredItems => _filteredItems;

    /// <summary>条目计数文本。</summary>
    public string ItemCountText => _itemCountText;

    /// <summary>操作反馈文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>是否存在等待权限确认或重试的原操作。</summary>
    public bool HasPendingPermissionRetry => _navigation.HasPendingPermissionRetry;

    /// <summary>重试按钮是否可用（授权进行中为 false）。</summary>
    public bool CanRequestPermissionRetry => _navigation.CanRequestPermissionRetry;

    /// <summary>是否正在申请权限。</summary>
    public bool IsAuthorizing => _navigation.IsAuthorizing;

    /// <summary>权限 / 提权冲突提示文案。</summary>
    public string PermissionPromptText => _navigation.PermissionPromptText;

    /// <summary>重试按钮文案。</summary>
    public string RetryActionText => _navigation.RetryActionText;

    /// <summary>软件导航是否启用「磁贴样式」（与开发者调试开关同步，默认开启）。</summary>
    public bool IsTileStyleEnabled => _isTileStyleEnabled;

    /// <summary>磁贴样式下：已隐藏的条目数量文本（供页面显示恢复上下文）。</summary>
    public string HiddenCountText => _hiddenCountText;

    /// <summary>
    /// 磁贴样式下当前展示的条目（隐藏项不出现；喜好置顶；按当前分类过滤）。
    /// 非磁贴样式时不使用此属性，页面仍绑定原 <see cref="FilteredItems"/> 列表。
    /// </summary>
    public IReadOnlyList<CatalogItemViewModel> VisibleTileItems => _visibleTileItems;

    /// <summary>
    /// 从偏好重新读取磁贴样式开关并刷新磁贴集合。设置页切换开关后，页面进入时调用。
    /// </summary>
    public void ReloadTileStyle()
    {
        var preferences = AppServices.Current.Preferences;
        _isTileStyleEnabled = preferences.CatalogTileStyleEnabled;
        RefreshTileItems();
        OnPropertyChanged(nameof(IsTileStyleEnabled));
        _itemCountText = _isTileStyleEnabled
            ? SelectedTileCountText
            : $"{_filteredItems.Count} 项";
        foreach (var item in _itemsById.Values)
        {
            item.RefreshTileState();
        }

        NotifyTileItemsChanged();
    }

    /// <summary>当前条目是否被收藏（磁贴样式）。</summary>
    public bool IsItemFavorite(CatalogItem item)
        => AppServices.Current.Preferences.CatalogFavoriteItems.Contains(item.Id, StringComparer.Ordinal);

    /// <summary>
    /// 磁贴右键「收藏/取消收藏」：写入偏好后刷新磁贴顺序（喜好置顶），保持列表集合不重建。
    /// </summary>
    public void ToggleItemFavorite(CatalogItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var nowFavorite = CatalogTileLogic.ToggleFavorite(AppServices.Current.Preferences, item.Id);
        ApplyTilePreferences();
        StatusText = nowFavorite ? $"已收藏「{item.Name}」，已排到前面。" : $"已取消收藏「{item.Name}」。";
        item.RefreshTileState();
        NotifyTileItemsChanged();
    }

    /// <summary>磁贴右键「隐藏此磁贴」：写入偏好后从磁贴列表移除，可在设置中恢复。</summary>
    public void HideItem(CatalogItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        CatalogTileLogic.Hide(AppServices.Current.Preferences, item.Id);
        ApplyTilePreferences();
        StatusText = $"已隐藏「{item.Name}」。可在设置 → 软件导航中恢复显示。";
        item.RefreshTileState();
        NotifyTileItemsChanged();
    }

    /// <summary>恢复全部隐藏的软件导航磁贴。</summary>
    public void RestoreHiddenItems()
    {
        var preferences = AppServices.Current.Preferences;
        var hidden = CatalogTileLogic.NormalizeIds(preferences.CatalogHiddenItems);
        if (hidden.Count == 0)
        {
            return;
        }

        preferences.CatalogHiddenItems = [];
        ApplyTilePreferences();
        StatusText = $"已恢复显示 {hidden.Count} 个隐藏的软件导航磁贴。";
        foreach (var item in _itemsById.Values)
        {
            item.RefreshTileState();
        }

        NotifyTileItemsChanged();
    }

    /// <summary>磁贴列表为空时的提示（没有条目还是全被筛选/隐藏）。</summary>
    public bool HasNoVisibleTiles => _visibleTileItems.Count == 0;

    /// <summary>是否显示标准列表布局（磁贴样式关闭时）。</summary>
    public bool ShowListLayout => !_isTileStyleEnabled;

    /// <summary>是否显示磁贴布局（磁贴样式开启时）。</summary>
    public bool ShowTileLayout => _isTileStyleEnabled;

    /// <summary>是否存在被隐藏的软件导航条目（用于显示“恢复隐藏磁贴”按钮）。</summary>
    public bool HasHiddenCatalogItems
        => CatalogTileLogic.NormalizeIds(AppServices.Current.Preferences.CatalogHiddenItems).Count > 0;

    /// <summary>目录没有任何条目时显示空态（列表或磁贴均可）。</summary>
    public bool IsEmptyAndLoaded => Data.Items.Count == 0;

    /// <summary>磁贴样式下当前筛选为空时的提示（仅磁贴模式且已加载内容时）。</summary>
    public bool ShowNoTileHint => _isTileStyleEnabled && Data.HasItems && _visibleTileItems.Count == 0;

    /// <summary>当前分类在磁贴样式下的可见条数文本。</summary>
    public string SelectedTileCountText
        => _selectedCategory == "全部"
            ? $"共 {_visibleTileItems.Count} 个磁贴"
            : $"{_selectedCategory}：{_visibleTileItems.Count} 个磁贴";

    /// <summary>
    /// 重新按偏好与当前分类物化磁贴列表；条目对象复用同一 _itemsById 字典，不重建实例。
    /// 分类过滤、喜好置顶与隐藏过滤统一委托给 Core 的 CatalogTileLogic。
    /// </summary>
    private void RefreshTileItems()
    {
        var preferences = AppServices.Current.Preferences;
        // 磁贴与列表共用同一分类筛选：当前分类下过滤后再隐藏过滤与喜好置顶。
        var source = _selectedCategory == "全部"
            ? Data.Items
            : Data.ByCategory(_selectedCategory);
        var byId = _itemsById;
        _visibleTileItems = CatalogTileLogic
            .Organize(source, preferences.CatalogFavoriteItems, preferences.CatalogHiddenItems)
            .Select(item => byId.TryGetValue(item.Id, out var vm) ? vm : new CatalogItemViewModel(this, item))
            .ToList();

        var hiddenCount = CatalogTileLogic.NormalizeIds(preferences.CatalogHiddenItems).Count;
        _hiddenCountText = hiddenCount > 0 ? $"已隐藏 {hiddenCount} 个条目（设置 → 软件导航 → 恢复显示）" : string.Empty;
    }

    /// <summary>磁贴偏好变化后，按最新偏好重建磁贴列表并通知相关属性。</summary>
    private void ApplyTilePreferences()
    {
        RefreshTileItems();
    }

    private void NotifyTileItemsChanged()
    {
        OnPropertyChanged(nameof(VisibleTileItems));
        OnPropertyChanged(nameof(HasNoVisibleTiles));
        OnPropertyChanged(nameof(ShowNoTileHint));
        OnPropertyChanged(nameof(HiddenCountText));
        OnPropertyChanged(nameof(SelectedTileCountText));
        OnPropertyChanged(nameof(HasHiddenCatalogItems));
        OnPropertyChanged(nameof(ItemCountText));
        OnPropertyChanged(nameof(ShowListLayout));
        OnPropertyChanged(nameof(ShowTileLayout));
        OnPropertyChanged(nameof(IsEmptyAndLoaded));
    }

    private IReadOnlyList<CatalogItemViewModel> MaterializeFilteredItems()
    {
        var source = _selectedCategory == "全部"
            ? Data.Items
            : Data.ByCategory(_selectedCategory);
        return CatalogTileLogic.Prioritize(source)
            .Select(i => _itemsById.TryGetValue(i.Id, out var vm) ? vm : new CatalogItemViewModel(this, i))
            .ToList();
    }

    /// <summary>
    /// 申请管理员权限确认并在成功后由主进程重试原打开操作。
    /// 只可在 UI 线程调用；授权等待发生在后台线程，结果封送回 UI 线程。
    /// 任何异常都转为状态提示，不向调用方抛出；取消或失败保持待重试项与原列表。
    /// </summary>
    public async Task RequestPermissionAndRetryAsync()
    {
        if (!_navigation.HasPendingPermissionRetry || _navigation.IsAuthorizing)
        {
            return;
        }

        try
        {
            await _navigation.RequestPermissionAndRetryAsync();
        }
        catch (Exception)
        {
            // 状态机内部已处理授权失败；这里兜底防止异常逃出异步 void 事件。
            SyncState("重试未能完成，请保持当前列表并稍后再次尝试。");
        }
    }

    internal void Open(CatalogRetryTarget target)
    {
        try
        {
            _navigation.Open(target);
        }
        catch (Exception)
        {
            SyncState("操作未能完成，请保持当前列表并稍后再次尝试。");
        }
    }

    internal void ReportStatus(string message) => _navigation.ReportStatus(message);

    private void OnNavigationChanged()
    {
        // 授权结果可能从后台线程回来：优先用 WinUI 的 DispatcherQueue 封送到 UI 线程。
        if (_uiDispatcher is not null)
        {
            if (!_uiDispatcher.HasThreadAccess)
            {
                _uiDispatcher.TryEnqueue(() => SyncState());
            }
            else
            {
                SyncState();
            }

            return;
        }

        if (_uiContext is not null && !ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            _uiContext.Post(_ => SyncState(), null);
        }
        else
        {
            SyncState();
        }
    }

    private void SyncState(string? overrideStatus = null)
    {
        if (overrideStatus is not null)
        {
            StatusText = overrideStatus;
        }
        else
        {
            StatusText = _navigation.StatusText;
        }

        OnPropertyChanged(nameof(HasPendingPermissionRetry));
        OnPropertyChanged(nameof(CanRequestPermissionRetry));
        OnPropertyChanged(nameof(IsAuthorizing));
        OnPropertyChanged(nameof(PermissionPromptText));
        OnPropertyChanged(nameof(RetryActionText));

        foreach (var item in _itemsById.Values)
        {
            item.NotifyBusyChanged();
        }
    }
}

/// <summary>单个条目的展示模型。</summary>
public sealed class CatalogItemViewModel : ObservableObject
{
    private readonly CatalogViewModel? _owner;
    private readonly CatalogItem _item;
    private readonly CatalogRetryTarget _target;
    private readonly Action<string>? _report;

    internal CatalogItemViewModel(CatalogViewModel owner, CatalogItem item)
    {
        _owner = owner;
        _item = item;
        _target = CatalogRetryTarget.From(item);
    }

    /// <summary>兼容既有构造：独立的报告回调仍可用。</summary>
    public CatalogItemViewModel(CatalogItem item, Action<string> report)
    {
        _item = item;
        _target = CatalogRetryTarget.From(item);
        _report = report ?? throw new ArgumentNullException(nameof(report));
    }

    /// <summary>名称。</summary>
    public string Name => _item.Name;

    /// <summary>条目稳定 Id（用于磁贴收藏 / 隐藏偏好）。</summary>
    public string Id => _item.Id;

    /// <summary>原始目录条目（供右键菜单创建与磁贴元数据读取）。</summary>
    public CatalogItem Item => _item;

    /// <summary>磁贴样式下是否已收藏（与优化磁贴喜好独立）。</summary>
    public bool IsFavorite
        => AppServices.Current.Preferences.CatalogFavoriteItems.Contains(_item.Id, StringComparer.Ordinal);

    /// <summary>磁贴样式下是否被隐藏。</summary>
    public bool IsHidden
        => AppServices.Current.Preferences.CatalogHiddenItems.Contains(_item.Id, StringComparer.Ordinal);

    /// <summary>磁贴样式下是否显示（未被隐藏）。</summary>
    public bool IsTileVisible => !IsHidden;

    /// <summary>收藏按钮 / 菜单文案。</summary>
    public string FavoriteActionText => IsFavorite ? "取消收藏" : "收藏此磁贴";

    /// <summary>磁贴元数据标签（Publisher · Category）。</summary>
    public string TileMetaText => string.IsNullOrWhiteSpace(Publisher) ? Category : $"{Publisher} · {Category}";

    /// <summary>收藏/隐藏变化后通知界面刷新磁贴状态。由宿主 ViewModel 在偏好写入后调用。</summary>
    public void RefreshTileState()
    {
        OnPropertyChanged(nameof(IsFavorite));
        OnPropertyChanged(nameof(IsHidden));
        OnPropertyChanged(nameof(IsTileVisible));
        OnPropertyChanged(nameof(FavoriteActionText));
    }

    /// <summary>发布者。</summary>
    public string Publisher => _item.Publisher;

    /// <summary>分类。</summary>
    public string Category => _item.Category;

    /// <summary>说明。</summary>
    public string Description => _item.Description ?? string.Empty;

    /// <summary>许可标注。</summary>
    public string LicenseNote => _item.LicenseNote ?? string.Empty;

    /// <summary>来源标签。</summary>
    public string SourceLabel => _item.SourceKind switch
    {
        CatalogSourceKind.MicrosoftStore => "微软商店",
        CatalogSourceKind.OfficialWebsite => "官方网站",
        _ => "命令行",
    };

    /// <summary>是否商店条目。</summary>
    public bool IsStoreItem => _item.SourceKind == CatalogSourceKind.MicrosoftStore;

    /// <summary>主操作按钮文案。</summary>
    public string ActionText => IsStoreItem ? "前往商店" : "前往官网";

    /// <summary>是否提供 winget 命令。</summary>
    public bool HasWingetCommand => !string.IsNullOrWhiteSpace(WingetCommandText);

    /// <summary>winget 命令文本。只展示与复制，不执行。</summary>
    public string? WingetCommandText => _item.BuildWingetCommandText();

    /// <summary>是否正在等待权限确认（授权期间禁用主按钮，避免重复触发）。</summary>
    public bool IsBusy => _owner?.IsAuthorizing == true;

    /// <summary>主操作按钮是否可用（授权确认期间暂时禁用，防止重复触发）。</summary>
    public bool IsNotBusy => !IsBusy;

    internal void NotifyBusyChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsNotBusy));
    }

    /// <summary>
    /// 打开主链接。只做系统导航（默认浏览器 / 微软商店协议），
    /// 不下载、不安装任何东西；任何启动异常都会转为页面提示。
    /// </summary>
    public void OpenPrimary()
    {
        if (_owner is not null)
        {
            _owner.Open(_target);
            return;
        }

        // 兼容旧构造：只报告，不改变宿主页面的列表状态。
        var url = _item.PrimaryUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            _report!($"{Name} 缺少可用链接");
            return;
        }

        try
        {
            var result = SystemUriLauncher.Launch(url, _item.BuildStoreWebUri());
            if (result.Succeeded)
            {
                if (result.ElevatedEdgeConflict)
                {
                    _report!($"已通过普通桌面方式请求打开：{Name}。检测到已有以提升权限运行的 Microsoft Edge 实例；若浏览器仍提示权限冲突，请先关闭该 Edge 实例后重试，或手动访问：{result.TargetUrl}");
                }
                else
                {
                    _report!(result.Method == SystemUriLaunchMethod.StoreWebFallback
                        ? $"商店链接打开失败，已改为打开商店网页：{Name}"
                        : $"已打开：{Name}");
                }

                return;
            }

            var reason = string.IsNullOrWhiteSpace(result.FailureReason)
                ? "系统未能启动浏览器或商店"
                : result.FailureReason;
            var manualUrl = string.IsNullOrWhiteSpace(result.TargetUrl) ? url : result.TargetUrl;
            _report!($"无法打开默认浏览器或微软商店（{reason}），请手动访问：{manualUrl}");
        }
        catch (Exception)
        {
            _report!($"无法打开默认浏览器或微软商店，请手动访问：{url}");
        }
    }

    /// <summary>把 winget 命令复制到剪贴板。</summary>
    public void CopyWingetCommand(Action<string> setClipboard)
    {
        var command = WingetCommandText;
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        setClipboard(command);
        if (_owner is not null)
        {
            _owner.ReportStatus("命令已复制，请自行在终端中执行");
        }
        else
        {
            _report!("命令已复制，请自行在终端中执行");
        }
    }
}
