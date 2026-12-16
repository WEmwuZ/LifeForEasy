using System.Globalization;
using System.Xml.Linq;

namespace LifeForEasy.Core.News;

/// <summary>
/// RSS 与 Atom 解析器。只用 System.Xml.Linq，不引入额外依赖。
///
/// 设计要点：解析失败的单个条目跳过，而不是让整个源作废。
/// </summary>
public static class RssParser
{
    /// <summary>摘要截断长度，避免长文占用悬浮窗空间。</summary>
    private const int SummaryLimit = 200;

    /// <summary>
    /// 解析 RSS/Atom 文本。返回条目与遇到的问题。
    /// </summary>
    public static RssParseResult Parse(string xml, NewsSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (string.IsNullOrWhiteSpace(xml))
        {
            return new RssParseResult([], ["内容为空"]);
        }

        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException ex)
        {
            return new RssParseResult([], [$"XML 解析失败：{ex.Message}"]);
        }

        var root = document.Root;
        if (root is null)
        {
            return new RssParseResult([], ["XML 没有根节点"]);
        }

        var items = IsAtom(root) ? ParseAtom(root, source) : ParseRss(root, source);
        return items;
    }

    private static bool IsAtom(XElement root)
        => string.Equals(root.Name.LocalName, "feed", StringComparison.OrdinalIgnoreCase);

    private static RssParseResult ParseRss(XElement root, NewsSource source)
    {
        var channel = root.Elements()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, "channel", StringComparison.OrdinalIgnoreCase));

        if (channel is null)
        {
            return new RssParseResult([], ["未找到 channel 节点"]);
        }

        var items = new List<NewsItem>();
        var errors = new List<string>();

        foreach (var element in channel.Elements()
                     .Where(e => string.Equals(e.Name.LocalName, "item", StringComparison.OrdinalIgnoreCase)))
        {
            var item = BuildItem(
                title: Value(element, "title"),
                link: Value(element, "link"),
                summary: Value(element, "description"),
                published: Value(element, "pubDate"),
                guid: Value(element, "guid"),
                source: source,
                errors: errors);

            if (item is not null)
            {
                items.Add(item);
            }
        }

        return new RssParseResult(items, errors);
    }

    private static RssParseResult ParseAtom(XElement root, NewsSource source)
    {
        var items = new List<NewsItem>();
        var errors = new List<string>();

        foreach (var element in root.Elements()
                     .Where(e => string.Equals(e.Name.LocalName, "entry", StringComparison.OrdinalIgnoreCase)))
        {
            // Atom 的 link 是自闭合元素，取 rel=alternate 或第一个带 href 的。
            var linkElement = element.Elements()
                .Where(e => string.Equals(e.Name.LocalName, "link", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(e => (string?)e.Attribute("rel") is null or "alternate");

            var link = (string?)linkElement?.Attribute("href") ?? Value(element, "id");

            var item = BuildItem(
                title: Value(element, "title"),
                link: link,
                summary: Value(element, "summary") ?? Value(element, "content"),
                published: Value(element, "published") ?? Value(element, "updated"),
                guid: Value(element, "id"),
                source: source,
                errors: errors);

            if (item is not null)
            {
                items.Add(item);
            }
        }

        return new RssParseResult(items, errors);
    }

    private static NewsItem? BuildItem(
        string? title,
        string? link,
        string? summary,
        string? published,
        string? guid,
        NewsSource source,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            errors.Add("条目缺少标题");
            return null;
        }

        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            errors.Add($"条目链接无效：{title}");
            return null;
        }

        var publishedAt = ParseDate(published) ?? DateTimeOffset.UtcNow;

        // 去重键必须包含源 Id：不同源可能使用相同的 guid 或相同链接，
        // 只按 guid 去重会把它们误判为重复条目。
        // 没有 guid 时退回用链接，同样带上源 Id。
        var localKey = string.IsNullOrWhiteSpace(guid) ? uri.AbsoluteUri : guid.Trim();
        var id = $"{source.Id}:{localKey}";

        return new NewsItem(
            id,
            CleanText(title),
            source.Name,
            uri,
            publishedAt,
            Truncate(CleanText(summary), SummaryLimit),
            source.Language);
    }

    private static string? Value(XElement parent, string localName)
        => parent.Elements()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase))
            ?.Value
            ?.Trim();

    /// <summary>
    /// 解析多种日期格式。RSS 用 RFC822，Atom 用 ISO8601，
    /// 部分源还会带时区缩写，因此逐个尝试。
    /// </summary>
    private static DateTimeOffset? ParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string[] formats =
        [
            "ddd, dd MMM yyyy HH:mm:ss zzz",
            "ddd, dd MMM yyyy HH:mm:ss 'GMT'",
            "ddd, dd MMM yyyy HH:mm:ss",
            "yyyy-MM-ddTHH:mm:sszzz",
            "yyyy-MM-ddTHH:mm:ss.fffzzz",
            "yyyy-MM-ddTHH:mm:ssZ",
            "yyyy-MM-dd HH:mm:ss",
        ];

        if (DateTimeOffset.TryParseExact(
                raw, formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out var exact))
        {
            return exact;
        }

        return DateTimeOffset.TryParse(
            raw, CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces, out var loose)
            ? loose
            : null;
    }

    /// <summary>去掉 HTML 标签与多余空白，只留纯文本。</summary>
    private static string CleanText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var text = raw;

        // 源里常见的实体先解码，再剥标签。
        text = System.Net.WebUtility.HtmlDecode(text);
        text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", " ");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
        return text.Trim();
    }

    private static string? Truncate(string? text, int limit)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return text.Length <= limit ? text : string.Concat(text.AsSpan(0, limit), "…");
    }


}

/// <summary>解析结果。</summary>
public sealed record RssParseResult(
    IReadOnlyList<NewsItem> Items,
    IReadOnlyList<string> Errors)
{
    /// <summary>是否解析到条目。</summary>
    public bool HasItems => Items.Count > 0;
}