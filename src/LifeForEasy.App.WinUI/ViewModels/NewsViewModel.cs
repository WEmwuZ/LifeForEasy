using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using LifeForEasy.App.WinUI.Services;
using LifeForEasy.Core.News;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace LifeForEasy.App.WinUI.ViewModels;

/// <summary>
/// 新闻组件展示模型。同时被内嵌页与悬浮窗使用。
///
/// 三态行为集中在 <see cref="NewsDisplayRules"/>，这里只做状态搬运。
/// </summary>
public sealed class NewsViewModel : ObservableObject
{
    private readonly NewsService _service;
    private readonly DispatcherQueue? _dispatcher;
    private NewsDisplayMode _mode = NewsDisplayMode.Embedded;
    private string _statusText = string.Empty;
    private bool _isRefreshing;
    private bool _isItemSelected;
    private NewsItemViewModel? _selectedItem;

    public NewsViewModel()
    {
        _service = AppServices.Current.News;

        // 定时刷新在后台线程完成并直接触发 Refreshed，
        // 列表与状态文本必须回到 UI 线程才能安全刷新，否则会抛
        // "应用程序调用一个已为另一线程整理的接口"。
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        _service.Refreshed += OnRefreshed;
        Preferences = new NewsPreferences();
        Mode = Preferences.Mode;
    }

    /// <summary>用户偏好。</summary>
    public NewsPreferences Preferences { get; }

    /// <summary>当前展示状态。</summary>
    public NewsDisplayMode Mode
    {
        get => _mode;
        private set
        {
            if (!SetField(ref _mode, value))
            {
                return;
            }

            Preferences.Mode = value;
            RaiseModeDependents();
        }
    }

    /// <summary>是否为悬浮窗形态。</summary>
    public bool IsFloating => NewsDisplayRules.IsFloating(Mode);

    /// <summary>新闻条目是否可点击（固定态下不可点）。</summary>
    public bool AllowsItemClick => NewsDisplayRules.AllowsItemClick(Mode);

    /// <summary>是否呈现锁定外观（固定态）。</summary>
    public bool IsContentLocked => NewsDisplayRules.IsContentLocked(Mode);

    /// <summary>是否处于固定态。</summary>
    public bool IsPinned => Mode == NewsDisplayMode.FloatingPinned;

    /// <summary>是否处于未固定的悬浮态。</summary>
    public bool IsFloatingUnpinned => Mode == NewsDisplayMode.FloatingUnpinned;

    /// <summary>是否处于内嵌态。</summary>
    public bool IsEmbedded => Mode == NewsDisplayMode.Embedded;

    /// <summary>固定按钮文案。</summary>
    public string PinButtonText => IsPinned ? "取消固定" : "固定";

    /// <summary>模式切换按钮文案。</summary>
    public string FloatButtonText => IsFloating ? "收回到主界面" : "切换为悬浮窗";

    /// <summary>固定态下的说明。</summary>
    public string LockedHintText => IsPinned
        ? "已固定：内容锁定不可点击，但仍会实时更新。点「取消固定」可恢复交互。"
        : string.Empty;

    /// <summary>条目列表。clickable 随模式变化，固定态下为 false。</summary>
    public IReadOnlyList<NewsItemViewModel> Items
        => _service.Items
            .Select(i => new NewsItemViewModel(i, Select, AllowsItemClick))
            .ToList();

    /// <summary>是否有内容。</summary>
    public bool HasItems => _service.Items.Count > 0;

    /// <summary>空状态文本。</summary>
    public string EmptyText => _service.GetFreshnessText();

    /// <summary>新鲜度文本。</summary>
    public string FreshnessText => _service.GetFreshnessText();

    /// <summary>是否正在刷新。</summary>
    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set => SetField(ref _isRefreshing, value);
    }

    /// <summary>操作反馈。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>当前是否打开了某条新闻的预览。</summary>
    public bool IsItemSelected
    {
        get => _isItemSelected;
        private set => SetField(ref _isItemSelected, value);
    }

    /// <summary>当前预览的新闻。</summary>
    public NewsItemViewModel? SelectedItem
    {
        get => _selectedItem;
        private set => SetField(ref _selectedItem, value);
    }

    /// <summary>是否需要弹"是否跳转原文"确认。</summary>
    public bool ShouldConfirmExternalOpen => Preferences.ShouldConfirmExternalOpen();

    /// <summary>
    /// 请求刷新。内嵌页与悬浮窗共享同一个 ViewModel，
    /// 用事件让实际持有页面的那一方去触发刷新，避免重复请求。
    /// </summary>
    public event EventHandler? RefreshRequested;

    /// <summary>触发刷新请求事件。</summary>
    public void RequestRefresh() => RefreshRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// 通知宿主显示预览面板。悬浮窗与内嵌页共用一套预览逻辑，
    /// 宿主各自决定怎么渲染。
    /// </summary>
    public event EventHandler? PreviewRequested;

    /// <summary>请求显示预览。</summary>
    public void ShowPreview() => PreviewRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>刷新数据。</summary>
    public async Task RefreshAsync()
    {
        if (IsRefreshing)
        {
            return;
        }

        IsRefreshing = true;
        try
        {
            var report = await _service.RefreshAsync();

            StatusText = report.HasFailures
                ? $"部分源失败：{string.Join("；", report.Failures)}"
                : $"已更新，新增 {report.AddedCount} 条";
        }
        catch (Exception ex)
        {
            StatusText = $"刷新失败：{ex.Message}";
        }
        finally
        {
            IsRefreshing = false;
            RaiseListDependents();
        }
    }

    /// <summary>
    /// 切换展示状态。固定态必须先取消固定才能收回，
    /// 避免误操作丢失锁定位置。
    /// </summary>
    public bool TrySetMode(NewsDisplayMode target)
    {
        if (!Preferences.TrySetMode(target))
        {
            StatusText = target == NewsDisplayMode.Embedded
                ? "请先取消固定，再收回主界面"
                : "无法切换到该状态";
            return false;
        }

        Mode = Preferences.Mode;
        return true;
    }

    /// <summary>切换悬浮窗形态。</summary>
    public void ToggleFloating()
        => TrySetMode(IsFloating ? NewsDisplayMode.Embedded : NewsDisplayMode.FloatingUnpinned);

    /// <summary>切换固定状态。</summary>
    public void TogglePinned()
        => TrySetMode(IsPinned ? NewsDisplayMode.FloatingUnpinned : NewsDisplayMode.FloatingPinned);

    /// <summary>打开某条新闻的预览。</summary>
    public void Select(NewsItem item)
    {
        // 固定态下条目锁定，点击无效。
        if (!AllowsItemClick)
        {
            return;
        }

        SelectedItem = new NewsItemViewModel(item, Select, true);
        IsItemSelected = true;
    }

    /// <summary>关闭预览。</summary>
    public void ClearSelection()
    {
        IsItemSelected = false;
        SelectedItem = null;
    }

    /// <summary>标记"不再提醒"，之后点击原文不再弹确认框。</summary>
    public void SuppressConfirmation()
    {
        Preferences.SuppressOpenConfirmation = true;
        OnPropertyChanged(nameof(ShouldConfirmExternalOpen));
    }

    private void OnRefreshed(object? sender, NewsRefreshReport e)
    {
        // 定时刷新在后台线程触发。不在 UI 线程时必须封送回主线程，
        // 否则 ItemsRepeater 与文本控件会在错误的线程上被访问。
        if (_dispatcher is { } dispatcher && !dispatcher.HasThreadAccess)
        {
            dispatcher.TryEnqueue(RaiseListDependents);
            return;
        }

        RaiseListDependents();
    }

    private void RaiseModeDependents()
    {
        OnPropertyChanged(nameof(IsFloating));
        OnPropertyChanged(nameof(AllowsItemClick));
        OnPropertyChanged(nameof(IsContentLocked));
        OnPropertyChanged(nameof(IsPinned));
        OnPropertyChanged(nameof(IsFloatingUnpinned));
        OnPropertyChanged(nameof(IsEmbedded));
        OnPropertyChanged(nameof(PinButtonText));
        OnPropertyChanged(nameof(FloatButtonText));
        OnPropertyChanged(nameof(LockedHintText));

        // 条目列表的 IsClickable 依赖当前模式，模式变化时需重建，
        // 否则固定后仍可点击（一次性绑定不会自动刷新）。
        OnPropertyChanged(nameof(Items));
    }

    private void RaiseListDependents()
    {
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(FreshnessText));
    }
}

/// <summary>单条新闻的展示模型。</summary>
public sealed class NewsItemViewModel(NewsItem item, Action<NewsItem> onSelect, bool isClickable)
{
    /// <summary>当前是否可点击。固定态下为 false，用于禁用点击层。</summary>
    public bool IsClickable { get; } = isClickable;

    /// <summary>底层条目。</summary>
    public NewsItem Item { get; } = item;

    /// <summary>标题。</summary>
    public string Title => Item.Title;

    /// <summary>来源。</summary>
    public string SourceName => Item.SourceName;

    /// <summary>发布时间文本。</summary>
    public string PublishedText
    {
        get
        {
            var elapsed = DateTimeOffset.UtcNow - Item.PublishedAt;
            if (elapsed.TotalMinutes < 1)
            {
                return "刚刚";
            }

            if (elapsed.TotalHours < 1)
            {
                return $"{(int)elapsed.TotalMinutes} 分钟前";
            }

            if (elapsed.TotalDays < 1)
            {
                return $"{(int)elapsed.TotalHours} 小时前";
            }

            return Item.PublishedAt.ToLocalTime().ToString("MM-dd HH:mm");
        }
    }

    /// <summary>摘要。</summary>
    public string Summary => Item.DisplaySummary;

    /// <summary>原文链接。</summary>
    public string LinkText => Item.Link.Host;

    /// <summary>选中该条目。</summary>
    public void Select() => onSelect(Item);

    /// <summary>打开原文链接。</summary>
    public void OpenOriginal()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Item.Link.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // 打开失败时静默，由上层提示。
        }
    }
}
