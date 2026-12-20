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

    /// <summary>玻璃悬浮窗标题（固定态标注「已固定」）。</summary>
    public string GlassTitleText => NewsGlassWindowRules.Title(Mode);

    /// <summary>固定态锁定说明短句（玻璃悬浮窗横幅使用）。</summary>
    public string GlassLockHintText => NewsGlassWindowRules.LockHintText(Mode);

    /// <summary>固定按钮的辅助提示。</summary>
    public string PinToolTipText => NewsGlassWindowRules.PinToolTipText(Mode);

    /// <summary>
    /// 未固定态描边图钉图标的可见性。直接暴露 Visibility 供 Window 根部的 x:Bind 使用
    /// （Window 根不支持 Converter）。
    /// </summary>
    public Visibility PinUnpinnedIconVisibility
        => NewsGlassWindowRules.ShowUnpinnedPinIcon(IsPinned) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>固定态实心香槟金图钉图标的可见性。</summary>
    public Visibility PinPinnedIconVisibility
        => NewsGlassWindowRules.ShowPinnedPinIcon(IsPinned) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>刷新按钮是否可用（刷新期间禁用）。</summary>
    public bool CanRefresh => NewsGlassWindowRules.CanRefresh(IsRefreshing);

    /// <summary>刷新按钮文案（刷新期间显示进度文案）。</summary>
    public string RefreshButtonText => NewsGlassWindowRules.RefreshButtonText(IsRefreshing);

    /// <summary>刷新按钮的辅助提示。</summary>
    public string RefreshToolTipText => NewsGlassWindowRules.RefreshToolTipText(IsRefreshing);

    /// <summary>模式切换按钮文案。</summary>
    public string FloatButtonText => IsFloating ? "收回到主界面" : "切换为悬浮窗";

    /// <summary>固定态下的说明。</summary>
    public string LockedHintText => IsPinned
        ? "已固定：仅固定按钮可点，窗口不可拖动或选中；资讯仍会实时更新。点「取消固定」可恢复交互。"
        : string.Empty;

    /// <summary>条目列表。clickable 随模式变化，固定态下为 false。</summary>
    public IReadOnlyList<NewsItemViewModel> Items
        => _service.Items
            .Select(i => new NewsItemViewModel(i, AllowsItemClick))
            .ToList();

    /// <summary>是否有内容。</summary>
    public bool HasItems => _service.Items.Count > 0;

    /// <summary>
    /// 固定态锁定横幅的可见性。直接暴露 Visibility，供 Window 根部的 x:Bind 使用：
    /// WinUI 对 Window XAML 中的 Converter 绑定会生成要求 FrameworkElement 根的代码而编译失败。
    /// </summary>
    public Visibility LockBannerVisibility => IsContentLocked ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>空状态文本的可见性（与 EmptyText 对应，供 Window 根的 x:Bind 直接绑定）。</summary>
    public Visibility EmptyStateVisibility => HasItems ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>空状态文本。</summary>
    public string EmptyText => _service.GetFreshnessText();

    /// <summary>新鲜度文本。</summary>
    public string FreshnessText => _service.GetFreshnessText();

    /// <summary>是否正在刷新。</summary>
    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (!SetField(ref _isRefreshing, value))
            {
                return;
            }

            OnPropertyChanged(nameof(CanRefresh));
            OnPropertyChanged(nameof(RefreshButtonText));
            OnPropertyChanged(nameof(RefreshToolTipText));
        }
    }

    /// <summary>操作反馈。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    /// <summary>
    /// 请求刷新。内嵌页与悬浮窗共享同一个 ViewModel，
    /// 用事件让实际持有页面的那一方去触发刷新，避免重复请求。
    /// </summary>
    public event EventHandler? RefreshRequested;

    /// <summary>触发刷新请求事件。</summary>
    public void RequestRefresh() => RefreshRequested?.Invoke(this, EventArgs.Empty);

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
        OnPropertyChanged(nameof(LockBannerVisibility));
        OnPropertyChanged(nameof(GlassTitleText));
        OnPropertyChanged(nameof(GlassLockHintText));
        OnPropertyChanged(nameof(PinToolTipText));
        OnPropertyChanged(nameof(PinUnpinnedIconVisibility));
        OnPropertyChanged(nameof(PinPinnedIconVisibility));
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
        OnPropertyChanged(nameof(EmptyStateVisibility));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(FreshnessText));
    }
}

/// <summary>单条新闻的展示模型。</summary>
public sealed class NewsItemViewModel(NewsItem item, bool isClickable)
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
