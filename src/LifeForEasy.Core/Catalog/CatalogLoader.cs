using System.Text.Json;
using System.Text.Json.Serialization;

namespace LifeForEasy.Core.Catalog;

/// <summary>
/// 软件目录加载器。目录是数据内容包，不加载任何代码。
///
/// 设计要点：加载时做严格校验，脏数据整条丢弃而不是让界面显示异常。
/// </summary>
public static class CatalogLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>从 JSON 文本解析目录。返回通过校验的条目。</summary>
    public static CatalogLoadResult Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new CatalogLoadResult([], ["目录内容为空"]);
        }

        CatalogDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<CatalogDocument>(json, Options);
        }
        catch (JsonException ex)
        {
            return new CatalogLoadResult([], [$"JSON 解析失败：{ex.Message}"]);
        }

        if (document?.Items is null || document.Items.Count == 0)
        {
            return new CatalogLoadResult([], ["目录中没有条目"]);
        }

        var items = new List<CatalogItem>();
        var errors = new List<string>();

        foreach (var dto in document.Items)
        {
            var (item, error) = Validate(dto);
            if (item is not null)
            {
                items.Add(item);
            }
            else if (error is not null)
            {
                errors.Add(error);
            }
        }

        return new CatalogLoadResult(items, errors);
    }

    /// <summary>从文件加载。</summary>
    public static CatalogLoadResult LoadFromFile(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new CatalogLoadResult([], [$"无法读取目录文件：{ex.Message}"]);
        }
    }

    private static (CatalogItem? Item, string? Error) Validate(CatalogItemDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Id))
        {
            return (null, "条目缺少 id");
        }

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            return (null, $"条目 {dto.Id} 缺少 name");
        }

        if (!Enum.TryParse<CatalogSourceKind>(dto.SourceKind, ignoreCase: true, out var kind))
        {
            return (null, $"条目 {dto.Id} 的 sourceKind 无效：{dto.SourceKind}");
        }

        // 商店条目必须有 ProductId，官网条目必须有合法 https 链接。
        switch (kind)
        {
            case CatalogSourceKind.MicrosoftStore when string.IsNullOrWhiteSpace(dto.StoreProductId):
                return (null, $"商店条目 {dto.Id} 缺少 storeProductId");

            case CatalogSourceKind.OfficialWebsite:
                if (string.IsNullOrWhiteSpace(dto.OfficialUrl))
                {
                    return (null, $"官网条目 {dto.Id} 缺少 officialUrl");
                }

                if (!IsHttpsUrl(dto.OfficialUrl))
                {
                    return (null, $"官网条目 {dto.Id} 的链接不是合法 https 地址：{dto.OfficialUrl}");
                }

                break;
        }

        return (new CatalogItem(
            dto.Id,
            dto.Name,
            dto.Category ?? "其他",
            dto.Publisher ?? "未知",
            kind,
            dto.StoreProductId,
            dto.OfficialUrl,
            dto.WingetId,
            dto.LicenseNote,
            dto.Description), null);
    }

    private static bool IsHttpsUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private sealed record CatalogDocument(
        string? SchemaVersion,
        string? UpdatedAt,
        List<CatalogItemDto>? Items);

    private sealed record CatalogItemDto(
        string? Id,
        string? Name,
        string? Category,
        string? Publisher,
        string? SourceKind,
        string? StoreProductId,
        string? OfficialUrl,
        string? WingetId,
        string? LicenseNote,
        string? Description);
}

/// <summary>目录加载结果。</summary>
public sealed record CatalogLoadResult(
    IReadOnlyList<CatalogItem> Items,
    IReadOnlyList<string> Errors)
{
    /// <summary>是否加载到有效条目。</summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>按分类分组。</summary>
    public IReadOnlyList<string> Categories
        => Items.Select(i => i.Category).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>取某个分类下的条目。</summary>
    public IReadOnlyList<CatalogItem> ByCategory(string category)
        => Items.Where(i => string.Equals(i.Category, category, StringComparison.Ordinal)).ToList();
}