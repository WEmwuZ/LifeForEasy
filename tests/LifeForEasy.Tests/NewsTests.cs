using LifeForEasy.Core.News;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>新闻解析与聚合测试。全部离线，不发起真实网络请求。</summary>
public sealed class NewsTests
{
    private static NewsSource Source => new("test", "测试源", "https://example.com/rss", "zh-CN");

    private const string RssSample = """
        <?xml version="1.0"?>
        <rss version="2.0">
          <channel>
            <title>测试频道</title>
            <item>
              <title>第一条新闻</title>
              <link>https://example.com/1</link>
              <description>这是第一条的摘要内容</description>
              <pubDate>Mon, 14 Dec 2026 10:00:00 GMT</pubDate>
              <guid>guid-1</guid>
            </item>
            <item>
              <title>第二条新闻</title>
              <link>https://example.com/2</link>
              <description><![CDATA[<p>带 HTML 的摘要</p>]]></description>
              <pubDate>Mon, 14 Dec 2026 11:00:00 GMT</pubDate>
              <guid>guid-2</guid>
            </item>
          </channel>
        </rss>
        """;

    [Fact]
    public void 应解析RSS条目()
    {
        var result = RssParser.Parse(RssSample, Source);

        Assert.Equal(2, result.Items.Count);
        Assert.Equal("第一条新闻", result.Items[0].Title);
        Assert.Equal("测试源", result.Items[0].SourceName);
    }

    [Fact]
    public void 摘要中的HTML标签应被剥离()
    {
        var result = RssParser.Parse(RssSample, Source);
        var second = result.Items.First(i => i.Title == "第二条新闻");

        Assert.DoesNotContain("<p>", second.Summary);
        Assert.Contains("带 HTML 的摘要", second.Summary);
    }

    [Fact]
    public void 链接无效的条目应被跳过()
    {
        const string xml = """
            <rss version="2.0"><channel>
              <item><title>坏链接</title><link>不是URL</link></item>
              <item><title>好链接</title><link>https://example.com/ok</link></item>
            </channel></rss>
            """;

        var result = RssParser.Parse(xml, Source);

        Assert.Single(result.Items);
        Assert.Equal("好链接", result.Items[0].Title);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void 缺少标题的条目应被跳过()
    {
        const string xml = """
            <rss version="2.0"><channel>
              <item><link>https://example.com/x</link></item>
            </channel></rss>
            """;

        Assert.Empty(RssParser.Parse(xml, Source).Items);
    }

    [Fact]
    public void 应解析Atom格式()
    {
        const string xml = """
            <feed xmlns="http://www.w3.org/2005/Atom">
              <entry>
                <title>Atom 条目</title>
                <link rel="alternate" href="https://example.com/atom-1"/>
                <summary>摘要文字</summary>
                <published>2026-12-14T10:00:00Z</published>
                <id>urn:atom-1</id>
              </entry>
            </feed>
            """;

        var result = RssParser.Parse(xml, Source);

        Assert.Single(result.Items);
        Assert.Equal("Atom 条目", result.Items[0].Title);
    }

    [Fact]
    public void 损坏的XML应返回错误而不是抛异常()
    {
        var result = RssParser.Parse("<rss", Source);

        Assert.Empty(result.Items);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public async Task 应合并多个源的条目并按时间倒序()
    {
        var aggregator = new NewsAggregator((_, _) => Task.FromResult(RssSample));
        var config = new NewsSourceConfig([Source, Source with { Id = "test2", Name = "第二源" }]);

        var report = await aggregator.RefreshAsync(config);

        Assert.Equal(4, report.TotalCount);
        var items = aggregator.Items;
        Assert.True(items[0].PublishedAt >= items[^1].PublishedAt);
    }

    [Fact]
    public async Task 重复条目应被去重()
    {
        var aggregator = new NewsAggregator((_, _) => Task.FromResult(RssSample));
        var config = new NewsSourceConfig([Source]);

        await aggregator.RefreshAsync(config);
        await aggregator.RefreshAsync(config);

        // 刷新两次，条目数不变（按 guid 去重）。
        Assert.Equal(2, aggregator.Items.Count);
    }

    [Fact]
    public async Task 单源失败不应影响其他源()
    {
        var callCount = 0;
        var aggregator = new NewsAggregator((url, _) =>
        {
            callCount++;
            if (url.Contains("bad", StringComparison.Ordinal))
            {
                throw new HttpRequestException("模拟网络失败");
            }

            return Task.FromResult(RssSample);
        });

        var config = new NewsSourceConfig([
            new NewsSource("good", "好源", "https://example.com/good", "zh-CN", 10),
            new NewsSource("bad", "坏源", "https://example.com/bad", "zh-CN", 20),
        ]);

        var report = await aggregator.RefreshAsync(config);

        Assert.True(report.HasFailures);
        Assert.Equal(2, report.TotalCount);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task 连续失败达阈值后应进入退避()
    {
        var aggregator = new NewsAggregator((_, _) => throw new HttpRequestException("一直失败"))
        {
            FailureThreshold = 2,
            BackoffInterval = TimeSpan.FromMinutes(60),
        };

        var config = new NewsSourceConfig([Source]);

        // 连续失败两次，达到阈值。
        await aggregator.RefreshAsync(config);
        await aggregator.RefreshAsync(config);

        // 第三次应被跳过。
        Assert.True(aggregator.ShouldSkip(Source, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task 全部失败时应保留已有缓存()
    {
        var shouldFail = false;
        var aggregator = new NewsAggregator((_, _) => shouldFail
            ? throw new HttpRequestException("失败")
            : Task.FromResult(RssSample));

        var config = new NewsSourceConfig([Source]);
        await aggregator.RefreshAsync(config);
        Assert.Equal(2, aggregator.Items.Count);

        // 之后全部失败，缓存不应丢失。
        shouldFail = true;
        await aggregator.RefreshAsync(config);

        Assert.Equal(2, aggregator.Items.Count);
    }

    [Fact]
    public async Task 超出上限时应裁剪最旧的条目()
    {
        var aggregator = new NewsAggregator((_, _) =>
        {
            var items = string.Join("", Enumerable.Range(0, 30).Select(i => $"""
                <item><title>新闻{i}</title><link>https://example.com/{i}</link>
                <pubDate>Mon, 14 Dec 2026 {i % 24:00}:00:00 GMT</pubDate>
                <guid>g-{Guid.NewGuid():N}</guid></item>
                """));
            return Task.FromResult($"<rss version=\"2.0\"><channel>{items}</channel></rss>");
        })
        {
            MaxItems = 20,
        };

        await aggregator.RefreshAsync(new NewsSourceConfig([Source]));

        Assert.Equal(20, aggregator.Items.Count);
    }

    [Fact]
    public void 默认源配置应只包含实测可用的源()
    {
        var config = NewsSourceConfig.Default;

        Assert.Equal(2, config.Enabled.Count);
        Assert.Contains(config.Enabled, s => s.Id == "ithome");
        Assert.Contains(config.Enabled, s => s.Id == "mydrivers");
    }

    [Fact]
    public void 摘要超长应被截断()
    {
        var longSummary = new string('字', 500);
        var item = new NewsItem(
            "id", "标题", "来源",
            new Uri("https://example.com"), DateTimeOffset.Now, longSummary);

        Assert.True(item.DisplaySummary.Length <= NewsItem.SummaryDisplayLength + 1);
    }
}