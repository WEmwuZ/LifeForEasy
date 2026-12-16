using LifeForEasy.Core.Changelog;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>版本历史解析测试。</summary>
public sealed class ChangelogTests
{
    private const string Sample = """
        {
          "currentVersion": "Alpha-0.002",
          "versions": [
            {
              "version": "Alpha-0.002",
              "releasedAt": "2026-12-20",
              "isCurrent": true,
              "sections": [
                {
                  "type": "added",
                  "items": [
                    { "title": "版本历史", "detail": "可在设置里查看变更记录。" }
                  ]
                },
                {
                  "type": "fixed",
                  "items": [
                    { "title": "对比度问题", "detail": "浅色主题下说明文字过浅。" }
                  ]
                }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void 应解析当前版本号()
    {
        var changelog = new Changelog().LoadFromJson(Sample);

        Assert.Equal("Alpha-0.002", changelog.CurrentVersion);
        Assert.True(changelog.HasVersions);
    }

    [Fact]
    public void 应解析变更分组与条目()
    {
        var changelog = new Changelog().LoadFromJson(Sample);
        var version = changelog.Versions[0];

        Assert.Equal(2, version.Sections.Count);
        Assert.Equal(ChangeKind.Added, version.Sections[0].Kind);
        Assert.Equal(ChangeKind.Fixed, version.Sections[1].Kind);
        Assert.Equal(2, version.ChangeCount);
    }

    [Fact]
    public void 新增用加号修复用减号()
    {
        var changelog = new Changelog().LoadFromJson(Sample);
        var version = changelog.Versions[0];

        var added = version.Sections.First(s => s.Kind == ChangeKind.Added);
        var fixedSection = version.Sections.First(s => s.Kind == ChangeKind.Fixed);

        Assert.Equal("+", added.Marker);
        Assert.Equal("-", fixedSection.Marker);
    }

    [Fact]
    public void 应标记当前版本()
    {
        var changelog = new Changelog().LoadFromJson(Sample);

        Assert.True(changelog.Versions[0].IsCurrent);
        Assert.Equal("当前版本", changelog.Versions[0].CurrentLabel);
    }

    [Fact]
    public void 未知变更类型应被跳过并记录()
    {
        const string xml = """
            {
              "currentVersion": "Alpha-0.001",
              "versions": [{
                "version": "Alpha-0.001",
                "sections": [
                  { "type": "unknown", "items": [{ "title": "X", "detail": "Y" }] },
                  { "type": "added", "items": [{ "title": "有效", "detail": "说明" }] }
                ]
              }]
            }
            """;

        var changelog = new Changelog().LoadFromJson(xml);

        Assert.Single(changelog.Versions[0].Sections);
        Assert.Contains(changelog.LoadErrors, e => e.Contains("unknown"));
    }

    [Fact]
    public void 缺标题的条目应被跳过()
    {
        const string xml = """
            {
              "currentVersion": "Alpha-0.001",
              "versions": [{
                "version": "Alpha-0.001",
                "sections": [{ "type": "added", "items": [{ "detail": "没有标题" }] }]
              }]
            }
            """;

        var changelog = new Changelog().LoadFromJson(xml);

        Assert.Empty(changelog.Versions);
        Assert.NotEmpty(changelog.LoadErrors);
    }

    [Fact]
    public void 损坏的Json应返回错误而不是抛异常()
    {
        var changelog = new Changelog().LoadFromJson("{ 不是 json }");

        Assert.False(changelog.HasVersions);
        Assert.NotEmpty(changelog.LoadErrors);
    }

    [Fact]
    public void 空版本列表应记录错误()
    {
        var changelog = new Changelog().LoadFromJson("""{ "currentVersion": "Alpha-0.001", "versions": [] }""");

        Assert.False(changelog.HasVersions);
        Assert.NotEmpty(changelog.LoadErrors);
    }

    [Fact]
    public void 缺少详细说明时HasDetail应为false()
    {
        var item = new ChangeItem("标题", string.Empty);

        Assert.False(item.HasDetail);
    }

    /// <summary>校验真实内容包的结构与格式约定。</summary>
    [Fact]
    public void 内置版本历史内容包应可解析且符合格式()
    {
        var path = FindContentFile("changelog.json");
        if (path is null)
        {
            return; // 内容包未部署时跳过，不误报
        }

        var changelog = new Changelog().LoadFromFile(path);

        Assert.True(changelog.HasVersions, "版本历史内容包解析失败");
        Assert.Empty(changelog.LoadErrors);

        // 首个版本应与 currentVersion 一致，且标记为当前版本
        var first = changelog.Versions[0];
        Assert.Equal(changelog.CurrentVersion, first.Version);
        Assert.True(first.IsCurrent);

        // 只有一个版本被标记为当前
        Assert.Single(changelog.Versions, v => v.IsCurrent);

        // 最新版本必须含新增与修复两类
        Assert.Contains(first.Sections, s => s.Kind == ChangeKind.Added);
        Assert.Contains(first.Sections, s => s.Kind == ChangeKind.Fixed);

        // 版本历史只保留标题，每条都必须有标题
        // （详细说明已按要求移除，不再校验 HasDetail）
        foreach (var version in changelog.Versions)
        {
            foreach (var section in version.Sections)
            {
                foreach (var item in section.Items)
                {
                    Assert.False(
                        string.IsNullOrWhiteSpace(item.Title),
                        $"{version.Version} 有条目缺少标题");
                }
            }
        }
    }

    private static string? FindContentFile(string fileName)
    {
        var probe = AppContext.BaseDirectory;
        for (var i = 0; i < 6 && !string.IsNullOrWhiteSpace(probe); i++)
        {
            var candidate = Path.Combine(probe, "content", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            probe = Path.GetDirectoryName(probe.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty;
        }

        return null;
    }
}