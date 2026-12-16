using LifeForEasy.Core.News;

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
http.DefaultRequestHeaders.TryAddWithoutValidation(
    "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) LifeForEasy/1.0");

var aggregator = new NewsAggregator(async (url, ct) =>
{
    using var response = await http.GetAsync(url, ct);
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadAsStringAsync(ct);
});

Console.WriteLine("=== 抓取默认源 ===");
var config = NewsSourceConfig.Default;
foreach (var s in config.Enabled)
{
    Console.WriteLine($"  {s.Name} ({s.Language}) {s.Url}");
}

var report = await aggregator.RefreshAsync(config);

Console.WriteLine();
Console.WriteLine($"新增: {report.AddedCount}  总数: {report.TotalCount}");
Console.WriteLine($"失败: {report.Failures.Count}");
foreach (var f in report.Failures) Console.WriteLine($"  ! {f}");
Console.WriteLine($"更新时间: {report.LastUpdatedAt:yyyy-MM-dd HH:mm:ss}");

Console.WriteLine();
Console.WriteLine("=== 前 8 条 ===");
foreach (var item in aggregator.Items.Take(8))
{
    Console.WriteLine($"  [{item.SourceName}] {item.Title}");
    Console.WriteLine($"    {item.PublishedAt.ToLocalTime():MM-dd HH:mm} | {item.Link.Host}");
    if (!string.IsNullOrEmpty(item.DisplaySummary))
        Console.WriteLine($"    摘要: {item.DisplaySummary[..Math.Min(60, item.DisplaySummary.Length)]}...");
}

Console.WriteLine();
Console.WriteLine("=== 第二次刷新（验证去重）===");
var second = await aggregator.RefreshAsync(config);
Console.WriteLine($"新增: {second.AddedCount}  总数: {second.TotalCount}");
Console.WriteLine(second.AddedCount == 0 ? "✅ 去重生效" : "⚠️ 出现重复");