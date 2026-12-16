namespace LifeForEasy.Core.News;

/// <summary>
/// 一个新闻源。只有公开 RSS，不需要 API Key。
/// 源清单放在内容包里，可随版本更新而不改代码。
/// </summary>
public sealed record NewsSource(
    string Id,
    string Name,
    string Url,
    string Language,
    int SortOrder = 0,
    bool EnabledByDefault = true);

/// <summary>新闻源配置。</summary>
public sealed record NewsSourceConfig(IReadOnlyList<NewsSource> Sources)
{
    /// <summary>启用的源。</summary>
    public IReadOnlyList<NewsSource> Enabled
        => Sources.Where(s => s.EnabledByDefault)
                  .OrderBy(s => s.SortOrder)
                  .ToList();

    /// <summary>默认源清单。
    ///
    /// 只收录实测可用的源。cnBeta 的 backend.php 返回 HTML、
    /// VideoCardz 返回 403、Tom's Hardware 与 The Verge 在大陆网络下
    /// 经常超时，这些都不放进默认清单，避免每次刷新都在等失败。
    /// </summary>
    public static NewsSourceConfig Default { get; } = new(
    [
        new NewsSource("ithome", "IT之家", "https://www.ithome.com/rss/", "zh-CN", 10),
        new NewsSource("mydrivers", "快科技", "https://rss.mydrivers.com/rss.aspx?Tid=1", "zh-CN", 20),
    ]);
}