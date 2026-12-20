namespace LifeForEasy.Core.News;

/// <summary>
/// 新闻聚合器。负责抓取、归一化、去重与退避。
///
/// 抓取层通过委托注入，Core 不直接依赖 HttpClient，
/// 这样单元测试可以完全离线运行。
/// </summary>
public sealed class NewsAggregator
{
    private readonly Func<string, CancellationToken, Task<string>> _fetch;
    private readonly Dictionary<string, SourceState> _states = new(StringComparer.Ordinal);
    private readonly List<NewsItem> _items = [];
    private readonly object _gate = new();

    public NewsAggregator(Func<string, CancellationToken, Task<string>> fetch)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        _fetch = fetch;
    }

    /// <summary>缓存保留条数上限。</summary>
    public int MaxItems { get; init; } = 200;

    /// <summary>单个源连续失败多少次后进入长退避。</summary>
    public int FailureThreshold { get; init; } = 3;

    /// <summary>正常刷新间隔。</summary>
    public TimeSpan NormalInterval { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>连续失败后的退避间隔。</summary>
    public TimeSpan BackoffInterval { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>当前缓存的条目，按发布时间倒序。</summary>
    public IReadOnlyList<NewsItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.OrderByDescending(i => i.PublishedAt).ToList();
            }
        }
    }

    /// <summary>最近一次成功刷新的时间。</summary>
    public DateTimeOffset? LastUpdatedAt { get; private set; }

    /// <summary>是否有任何数据（含缓存）。</summary>
    public bool HasData => Items.Count > 0;

    /// <summary>某个源是否应跳过本次刷新（处于退避中）。</summary>
    public bool ShouldSkip(NewsSource source, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (!_states.TryGetValue(source.Id, out var state))
        {
            return false;
        }

        if (state.ConsecutiveFailures < FailureThreshold)
        {
            return false;
        }

        return now - state.LastAttempt < BackoffInterval;
    }

    /// <summary>
    /// 刷新全部启用的源。单源失败不影响其他源。
    /// </summary>
    public async Task<NewsRefreshReport> RefreshAsync(
        NewsSourceConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        var now = DateTimeOffset.UtcNow;
        var failures = new List<string>();
        var added = 0;
        var attempted = 0;

        foreach (var source in config.Enabled)
        {
            if (ShouldSkip(source, now))
            {
                failures.Add($"{source.Name}：连续失败已进入退避");
                continue;
            }

            attempted++;

            try
            {
                var xml = await _fetch(source.Url, cancellationToken).ConfigureAwait(false);
                var parsed = RssParser.Parse(xml, source);

                if (!parsed.HasItems)
                {
                    RecordFailure(source, parsed.Errors);
                    failures.Add($"{source.Name}：{string.Join("；", parsed.Errors)}");
                    continue;
                }

                RecordSuccess(source);
                added += MergeInto(parsed.Items);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                RecordFailure(source, [ex.Message]);
                failures.Add($"{source.Name}：{ex.Message}");
            }
        }

        if (attempted > 0 && failures.Count < attempted)
        {
            lock (_gate)
            {
                LastUpdatedAt = now;
            }
        }

        return new NewsRefreshReport(added, Items.Count, failures, LastUpdatedAt);
    }

    /// <summary>清空已缓存的资讯条目与最近更新时间（模块停用或退出时使用）。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            LastUpdatedAt = null;
        }
    }

    /// <summary>把新条目合并进缓存，按 Id 去重，并裁剪到上限。</summary>
    private int MergeInto(IReadOnlyList<NewsItem> incoming)
    {
        lock (_gate)
        {
            var existing = _items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
            var added = 0;

            foreach (var item in incoming)
            {
                if (existing.Add(item.Id))
                {
                    _items.Add(item);
                    added++;
                }
            }

            if (_items.Count > MaxItems)
            {
                var trimmed = _items
                    .OrderByDescending(i => i.PublishedAt)
                    .Take(MaxItems)
                    .ToList();

                _items.Clear();
                _items.AddRange(trimmed);
            }

            return added;
        }
    }

    private void RecordSuccess(NewsSource source)
        => _states[source.Id] = new SourceState(0, DateTimeOffset.UtcNow);

    private void RecordFailure(NewsSource source, IReadOnlyList<string> errors)
    {
        var previous = _states.TryGetValue(source.Id, out var state) ? state : new SourceState(0, default);
        _states[source.Id] = previous with
        {
            ConsecutiveFailures = previous.ConsecutiveFailures + 1,
            LastAttempt = DateTimeOffset.UtcNow,
            LastErrors = errors,
        };
    }

    /// <summary>某个源的失败记录，供诊断展示。</summary>
    public IReadOnlyList<string> ErrorsOf(string sourceId)
        => _states.TryGetValue(sourceId, out var state) ? state.LastErrors : [];

    private sealed record SourceState(
        int ConsecutiveFailures,
        DateTimeOffset LastAttempt,
        IReadOnlyList<string>? LastErrors = null)
    {
        public IReadOnlyList<string> LastErrors { get; init; } = LastErrors ?? [];
    }
}

/// <summary>一次刷新的结果。</summary>
public sealed record NewsRefreshReport(
    int AddedCount,
    int TotalCount,
    IReadOnlyList<string> Failures,
    DateTimeOffset? LastUpdatedAt)
{
    /// <summary>是否有源失败。</summary>
    public bool HasFailures => Failures.Count > 0;

    /// <summary>是否全部源都失败。</summary>
    public bool AllFailed => Failures.Count > 0 && AddedCount == 0;
}
