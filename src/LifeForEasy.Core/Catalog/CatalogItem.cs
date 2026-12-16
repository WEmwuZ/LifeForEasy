namespace LifeForEasy.Core.Catalog;

/// <summary>软件导航条目的来源类型。</summary>
public enum CatalogSourceKind
{
    /// <summary>微软商店有该应用，跳转 PDP。</summary>
    MicrosoftStore = 0,

    /// <summary>商店没有，跳转官方网站下载页。</summary>
    OfficialWebsite = 1,

    /// <summary>仅提供 winget 命令文本供用户复制，应用不执行。</summary>
    WingetCommand = 2,
}

/// <summary>
/// 软件目录条目。本产品只做导航，不托管、不分发、不静默安装任何
/// 第三方软件。
/// </summary>
public sealed record CatalogItem(
    string Id,
    string Name,
    string Category,
    string Publisher,
    CatalogSourceKind SourceKind,
    string? StoreProductId = null,
    string? OfficialUrl = null,
    string? WingetId = null,
    string? LicenseNote = null,
    string? Description = null)
{
    /// <summary>生成商店 PDP 深链接。ProductId 缺失时返回 null。</summary>
    public string? BuildStoreUri()
        => string.IsNullOrWhiteSpace(StoreProductId)
            ? null
            : $"ms-windows-store://pdp/?ProductId={StoreProductId}";

    /// <summary>生成商店网页兜底链接。</summary>
    public string? BuildStoreWebUri()
        => string.IsNullOrWhiteSpace(StoreProductId)
            ? null
            : $"https://apps.microsoft.com/detail/{StoreProductId}";

    /// <summary>
    /// 生成供用户复制的 winget 命令文本。
    /// 应用只提供文本，不会自动执行。
    /// </summary>
    public string? BuildWingetCommandText()
        => string.IsNullOrWhiteSpace(WingetId)
            ? null
            : $"winget install --id {WingetId} -e";

    /// <summary>主操作应打开的链接：商店条目优先 PDP，其余用官网。</summary>
    public string? PrimaryUrl => SourceKind == CatalogSourceKind.MicrosoftStore
        ? BuildStoreUri() ?? BuildStoreWebUri()
        : OfficialUrl;
}