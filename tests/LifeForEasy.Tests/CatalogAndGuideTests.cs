using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Guides;
using LifeForEasy.Core.Hardware;
using LifeForEasy.Core.Tweaks;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>软件目录与显卡引导内容包的加载与校验测试。</summary>
public sealed class CatalogAndGuideTests
{
    // ── 软件目录 ──────────────────────────────────────────────

    [Fact]
    public void 商店条目应生成PDP深链接()
    {
        var json = """
        {
          "items": [
            {
              "id": "vscode", "name": "VS Code", "category": "开发",
              "publisher": "Microsoft", "sourceKind": "MicrosoftStore",
              "storeProductId": "XP9KHM4BK9FZ7Q"
            }
          ]
        }
        """;

        var result = CatalogLoader.Parse(json);

        Assert.Single(result.Items);
        Assert.Equal(
            "ms-windows-store://pdp/?ProductId=XP9KHM4BK9FZ7Q",
            result.Items[0].BuildStoreUri());
    }

    [Fact]
    public void 商店条目缺少ProductId应被丢弃()
    {
        var json = """
        { "items": [ { "id": "x", "name": "X", "sourceKind": "MicrosoftStore" } ] }
        """;

        var result = CatalogLoader.Parse(json);

        Assert.Empty(result.Items);
        Assert.Contains(result.Errors, e => e.Contains("storeProductId"));
    }

    [Fact]
    public void 官网条目缺少链接应被丢弃()
    {
        var json = """
        { "items": [ { "id": "x", "name": "X", "sourceKind": "OfficialWebsite" } ] }
        """;

        var result = CatalogLoader.Parse(json);

        Assert.Empty(result.Items);
        Assert.Contains(result.Errors, e => e.Contains("officialUrl"));
    }

    [Fact]
    public void 官网链接必须是Https()
    {
        var json = """
        { "items": [ { "id": "x", "name": "X", "sourceKind": "OfficialWebsite",
                       "officialUrl": "http://example.com" } ] }
        """;

        var result = CatalogLoader.Parse(json);

        Assert.Empty(result.Items);
        Assert.Contains(result.Errors, e => e.Contains("https"));
    }

    [Fact]
    public void winget命令只生成文本不执行()
    {
        var json = """
        { "items": [ { "id": "7zip", "name": "7-Zip", "sourceKind": "OfficialWebsite",
                       "officialUrl": "https://www.7-zip.org/", "wingetId": "7zip.7zip" } ] }
        """;

        var result = CatalogLoader.Parse(json);

        Assert.Single(result.Items);
        Assert.Equal(
            "winget install --id 7zip.7zip -e",
            result.Items[0].BuildWingetCommandText());
    }

    [Fact]
    public void 无效的来源类型应被丢弃()
    {
        var json = """
        { "items": [ { "id": "x", "name": "X", "sourceKind": "Unknown" } ] }
        """;

        var result = CatalogLoader.Parse(json);

        Assert.Empty(result.Items);
        Assert.Contains(result.Errors, e => e.Contains("sourceKind"));
    }

    [Fact]
    public void 损坏的Json应返回错误而不是抛异常()
    {
        var result = CatalogLoader.Parse("{ 这不是 json }");

        Assert.Empty(result.Items);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void 空目录应返回错误()
    {
        Assert.Empty(CatalogLoader.Parse("").Items);
        Assert.Empty(CatalogLoader.Parse("""{ "items": [] }""").Items);
    }

    // ── 显卡引导 ──────────────────────────────────────────────

    private static string MakeGuideJson(string vendor, string extra = "") => $$"""
        {
          "vendor": "{{vendor}}",
          "entries": [
            {
              "id": "{{vendor}}.test",
              "title": "测试条目",
              "section": "驱动获取",
              "body": "正文",
              "officialUrl": "https://example.com/",
              "contributor": "预置",
              "verifiedOn": "2026-12-14",
              "riskLevel": "Safe",
              "isCommunity": false
            }{{extra}}
          ]
        }
        """;

    [Fact]
    public void 有效内容包应正确解析厂商()
    {
        var catalog = new GuideCatalog().LoadFromJson(MakeGuideJson("Nvidia"));

        Assert.Single(catalog.All);
        Assert.Equal(GpuVendor.Nvidia, catalog.All[0].Vendor);
        Assert.Empty(catalog.LoadErrors);
    }

    [Fact]
    public void 非Https链接的条目应被丢弃()
    {
        var json = """
        {
          "vendor": "Nvidia",
          "entries": [
            { "id": "a", "title": "T", "officialUrl": "http://insecure.com",
              "verifiedOn": "2026-12-14" }
          ]
        }
        """;

        var catalog = new GuideCatalog().LoadFromJson(json);

        Assert.Empty(catalog.All);
        Assert.Contains(catalog.LoadErrors, e => e.Contains("https"));
    }

    [Fact]
    public void 未知厂商应被拒绝()
    {
        var catalog = new GuideCatalog().LoadFromJson(MakeGuideJson("UnknownVendor"));

        Assert.Empty(catalog.All);
        Assert.Contains(catalog.LoadErrors, e => e.Contains("未知厂商"));
    }

    [Fact]
    public void 无效日期应被丢弃()
    {
        var json = """
        {
          "vendor": "Amd",
          "entries": [
            { "id": "a", "title": "T", "officialUrl": "https://example.com",
              "verifiedOn": "not-a-date" }
          ]
        }
        """;

        var catalog = new GuideCatalog().LoadFromJson(json);

        Assert.Empty(catalog.All);
        Assert.Contains(catalog.LoadErrors, e => e.Contains("verifiedOn"));
    }

    [Fact]
    public void 社区贡献内容应正确标注来源()
    {
        var json = """
        {
          "vendor": "Intel",
          "entries": [
            { "id": "a", "title": "T", "officialUrl": "https://example.com",
              "verifiedOn": "2026-12-14", "contributor": "社区", "isCommunity": true }
          ]
        }
        """;

        var catalog = new GuideCatalog().LoadFromJson(json);

        Assert.Single(catalog.All);
        Assert.True(catalog.All[0].IsCommunityContribution);
        Assert.Equal("社区贡献", catalog.All[0].SourceLabel);
    }

    [Fact]
    public void 按硬件快照应只返回匹配厂商的内容()
    {
        var catalog = new GuideCatalog()
            .LoadFromJson(MakeGuideJson("Nvidia"))
            .LoadFromJson(MakeGuideJson("Amd"));

        var snapshot = new HardwareSnapshot(
            "Windows 11", "22631", "CPU", 8, 16L * 1024 * 1024 * 1024,
            [new GpuInfo("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia)],
            DateTimeOffset.UtcNow);

        var entries = catalog.ForSnapshot(snapshot);

        Assert.Single(entries);
        Assert.Equal(GpuVendor.Nvidia, entries[0].Vendor);
    }

    [Fact]
    public void 双显卡机型应返回两个厂商的内容()
    {
        var catalog = new GuideCatalog()
            .LoadFromJson(MakeGuideJson("Nvidia"))
            .LoadFromJson(MakeGuideJson("Intel"));

        var snapshot = new HardwareSnapshot(
            "Windows 11", "22631", "CPU", 8, 16L * 1024 * 1024 * 1024,
            [
                new GpuInfo("Intel UHD Graphics", GpuVendor.Intel, IsIntegrated: true),
                new GpuInfo("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia),
            ],
            DateTimeOffset.UtcNow);

        var entries = catalog.ForSnapshot(snapshot);

        Assert.Equal(2, entries.Count);
    }

    [Fact]
    public void 按板块分组应保持原始顺序()
    {
        var entries = new List<GuideEntry>
        {
            new("a", GpuVendor.Nvidia, "A", "驱动获取", "b",
                "https://example.com", null, "预置", new DateOnly(2026, 12, 14), RiskLevel.Safe),
            new("b", GpuVendor.Nvidia, "B", "面板设置", "b",
                "https://example.com", null, "预置", new DateOnly(2026, 12, 14), RiskLevel.Safe),
            new("c", GpuVendor.Nvidia, "C", "驱动获取", "b",
                "https://example.com", null, "预置", new DateOnly(2026, 12, 14), RiskLevel.Safe),
        };

        var sections = GuideCatalog.GroupBySection(entries);

        Assert.Equal(2, sections.Count);
        Assert.Equal("驱动获取", sections[0].Name);
        Assert.Equal(2, sections[0].Entries.Count);
        Assert.Equal("面板设置", sections[1].Name);
    }

    [Fact]
    public void 超过180天的内容应标记过期()
    {
        var entry = new GuideEntry(
            "a", GpuVendor.Nvidia, "T", "S", "b",
            "https://example.com", null, "预置",
            new DateOnly(2025, 1, 1), RiskLevel.Safe);

        Assert.True(entry.IsStale(new DateOnly(2026, 12, 14)));
    }
}