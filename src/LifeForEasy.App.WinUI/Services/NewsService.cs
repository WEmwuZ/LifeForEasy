using LifeForEasy.Core.News;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 新闻服务。全局单例，内嵌页与悬浮窗共享同一份数据与刷新状态。
/// 定时刷新严格跟随科技资讯模块开关：模块启用时启动，关闭时停止并清空内存缓存。
///
/// 刷新策略：
///   - 定时器按 NormalInterval 触发；
///   - 连续失败达阈值后该源自动退避到 BackoffInterval；
///   - 全部失败时保留缓存，界面标注"数据更新于 X 分钟前"。
/// </summary>
public sealed class NewsService : IDisposable
{
    private readonly NewsAggregator _aggregator;
    private readonly HttpClient _httpClient;
    private readonly Timer _timer;
    private volatile bool _disposed;
    private volatile bool _enabled;

    public NewsService()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(12),
        };
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) LifeForEasy/1.0");

        _aggregator = new NewsAggregator(FetchAsync);
        _timer = new Timer(_ => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>新闻源配置。</summary>
    public NewsSourceConfig Config { get; } = NewsSourceConfig.Default;

    /// <summary>当前条目。</summary>
    public IReadOnlyList<NewsItem> Items => _aggregator.Items;

    /// <summary>最近更新时间。</summary>
    public DateTimeOffset? LastUpdatedAt => _aggregator.LastUpdatedAt;

    /// <summary>刷新完成事件，供 UI 更新。</summary>
    public event EventHandler<NewsRefreshReport>? Refreshed;

    /// <summary>当前是否启用定时刷新（由科技资讯模块开关控制）。</summary>
    public bool IsEnabled => _enabled;

    /// <summary>
    /// 启用资讯服务并立即发起首次刷新；后续由定时器按正常间隔刷新。
    /// 重复调用无副作用。
    /// </summary>
    public void Start()
    {
        if (_disposed || _enabled)
        {
            return;
        }

        _enabled = true;
        _timer.Change(TimeSpan.Zero, _aggregator.NormalInterval);
    }

    /// <summary>
    /// 停用资讯服务：停止后续定时刷新并清空内存中的资讯缓存。
    /// 已经发出的 HTTP 请求可能由系统或源站完成，但结果不会被保留。
    /// </summary>
    public void Stop()
    {
        if (_disposed || !_enabled)
        {
            return;
        }

        _enabled = false;
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        _aggregator.Clear();
    }

    /// <summary>
    /// 执行一次刷新。仅模块启用时才会访问网络；并发调用由聚合器的锁保护。
    /// </summary>
    public async Task<NewsRefreshReport> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !_enabled)
        {
            return new NewsRefreshReport(0, _aggregator.Items.Count, [], _aggregator.LastUpdatedAt);
        }

        var report = await _aggregator.RefreshAsync(Config, cancellationToken).ConfigureAwait(false);

        // 刷新期间模块被关闭或应用退出：丢弃结果并确保缓存为空、不通知 UI。
        if (_disposed || !_enabled)
        {
            _aggregator.Clear();
            return new NewsRefreshReport(0, 0, [], null);
        }

        Refreshed?.Invoke(this, report);
        return report;
    }

    /// <summary>取"数据更新于 X 分钟前"的文本。</summary>
    public string GetFreshnessText()
    {
        if (LastUpdatedAt is null)
        {
            return Items.Count > 0 ? "显示缓存数据" : "尚未获取数据";
        }

        var elapsed = DateTimeOffset.UtcNow - LastUpdatedAt.Value;

        return elapsed.TotalMinutes switch
        {
            < 1 => "刚刚更新",
            < 60 => $"更新于 {(int)elapsed.TotalMinutes} 分钟前",
            _ => $"更新于 {(int)elapsed.TotalHours} 小时前",
        };
    }

    private async Task<string> FetchAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await _httpClient
            .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _enabled = false;
        _timer.Dispose();
        _aggregator.Clear();
        _httpClient.Dispose();
    }
}
