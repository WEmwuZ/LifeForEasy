namespace LifeForEasy.Core.News;

/// <summary>
/// 一条新闻。只保留标题、来源、时间、链接与截断摘要，
/// 不做全文转载。
/// </summary>
public sealed record NewsItem(
    string Id,
    string Title,
    string SourceName,
    Uri Link,
    DateTimeOffset PublishedAt,
    string? Summary = null,
    string? Language = null)
{
    /// <summary>摘要展示上限，超出截断并加省略号。</summary>
    public const int SummaryDisplayLength = 80;

    /// <summary>获取用于展示的摘要文本。</summary>
    public string DisplaySummary
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Summary))
            {
                return string.Empty;
            }

            var trimmed = Summary.Trim();
            return trimmed.Length <= SummaryDisplayLength
                ? trimmed
                : string.Concat(trimmed.AsSpan(0, SummaryDisplayLength), "…");
        }
    }
}