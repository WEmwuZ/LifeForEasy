using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Changelog;
using LifeForEasy.Core.Guides;

namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 内容包加载。内容包是随版本发布的 JSON 数据，不加载任何代码。
///
/// 内容包目录解析顺序：
///   1. 程序目录下的 content\（打包后位于包内，开发期为输出目录）
///   2. 仓库根的 content\（开发期直接运行 exe 时）
/// 找不到时返回空的加载结果，界面显示友好提示而不是崩溃。
/// </summary>
public sealed class ContentProvider
{
    private readonly Lazy<CatalogLoadResult> _catalog;
    private readonly Lazy<GuideCatalog> _guides;
    private readonly Lazy<Changelog> _changelog;

    public ContentProvider()
    {
        _catalog = new Lazy<CatalogLoadResult>(LoadCatalog);
        _guides = new Lazy<GuideCatalog>(LoadGuides);
        _changelog = new Lazy<Changelog>(LoadChangelog);
    }

    /// <summary>软件目录。</summary>
    public CatalogLoadResult Catalog => _catalog.Value;

    /// <summary>显卡引导内容库。</summary>
    public GuideCatalog Guides => _guides.Value;

    /// <summary>版本历史。</summary>
    public Changelog Changelog => _changelog.Value;

    private static CatalogLoadResult LoadCatalog()
    {
        var path = ResolveContentFile("catalog", "catalog.json");
        return path is null
            ? new CatalogLoadResult([], ["未找到软件目录内容包"])
            : CatalogLoader.LoadFromFile(path);
    }

    private static Changelog LoadChangelog()
    {
        var path = ResolveContentFile(string.Empty, "changelog.json");

        if (path is null)
        {
            var empty = new Changelog();
            empty.LoadErrors.Add("未找到版本历史内容包");
            return empty;
        }

        return new Changelog().LoadFromFile(path);
    }

    private static GuideCatalog LoadGuides()
    {
        var catalog = new GuideCatalog();

        foreach (var name in new[] { "nvidia.json", "amd.json", "intel.json" })
        {
            var path = ResolveContentFile("guides", name);
            if (path is null)
            {
                catalog.LoadErrors.Add($"未找到 {name}");
                continue;
            }

            catalog.LoadFromFile(path);
        }

        return catalog;
    }

    /// <summary>在若干候选根目录下查找内容文件。</summary>
    private static string? ResolveContentFile(string folder, string fileName)
    {
        foreach (var root in CandidateRoots())
        {
            // folder 为空表示 content 根目录下的文件（如 changelog.json）。
            var candidate = string.IsNullOrEmpty(folder)
                ? Path.Combine(root, "content", fileName)
                : Path.Combine(root, "content", folder, fileName);

            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidateRoots()
    {
        // 1. 程序目录（打包后内容随包部署在这里）
        foreach (var dir in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath) ?? string.Empty })
        {
            if (!string.IsNullOrWhiteSpace(dir))
            {
                yield return dir;
            }
        }

        // 2. 从输出目录向上找仓库根（开发期运行 bin\...\exe 的场景）
        var probe = AppContext.BaseDirectory;
        for (var i = 0; i < 6 && !string.IsNullOrWhiteSpace(probe); i++)
        {
            var content = Path.Combine(probe, "content");
            if (Directory.Exists(content))
            {
                yield return probe;
            }

            probe = Path.GetDirectoryName(probe.TrimEnd(Path.DirectorySeparatorChar))
                ?? string.Empty;
        }
    }
}
