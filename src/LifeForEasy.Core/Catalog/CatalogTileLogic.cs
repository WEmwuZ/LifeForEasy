namespace LifeForEasy.Core.Catalog;

/// <summary>
/// 软件导航「磁贴样式」使用的偏好存储契约。由 App.WinUI 的 UserPreferences 实现；
/// 收藏/隐藏使用独立于优化功能磁贴的键，避免两个模块互相影响。
/// </summary>
public interface ICatalogTilePreferences
{
    /// <summary>是否启用磁贴样式（默认开启；关闭时恢复旧列表布局）。</summary>
    bool CatalogTileStyleEnabled { get; set; }

    /// <summary>软件导航磁贴中收藏的条目 Id。</summary>
    IReadOnlyList<string> CatalogFavoriteItems { get; set; }

    /// <summary>软件导航磁贴中隐藏的条目 Id。</summary>
    IReadOnlyList<string> CatalogHiddenItems { get; set; }
}

/// <summary>软件导航磁贴右键菜单的操作类型。</summary>
public enum CatalogTileActionKind
{
    /// <summary>打开主链接（前往官网 / 前往商店）。</summary>
    Open,

    /// <summary>分隔线。</summary>
    Separator,

    /// <summary>收藏 / 取消收藏。</summary>
    Favorite,

    /// <summary>隐藏此磁贴。</summary>
    Hide,
}

/// <summary>磁贴右键菜单的一项，由界面层映射为直属 MenuFlyoutItem。</summary>
public sealed record CatalogTileAction(
    CatalogTileActionKind Kind,
    string Text,
    string Glyph)
{
    /// <summary>是否为分隔线。</summary>
    public bool IsSeparator => Kind == CatalogTileActionKind.Separator;
}

/// <summary>
/// 软件导航磁贴样式的纯逻辑：与优化功能磁贴一致的「喜好置顶 + 隐藏过滤」排序，
/// 以及右键菜单项序列。不依赖 WinUI，便于单元测试。
/// </summary>
public static class CatalogTileLogic
{
    /// <summary>
    /// 软件导航默认靠前显示的应用 Id（按展示优先级）：微信、QQ、哔哩哔哩、7-zip。
    /// 仅影响非收藏条目的相对顺序；收藏条目始终排在它们前面。
    /// </summary>
    public static readonly IReadOnlyList<string> PriorityFirstIds =
        ["wechat", "qq", "bilibili", "7zip"];

    private static int PriorityIndex(string id)
    {
        for (var i = 0; i < PriorityFirstIds.Count; i++)
        {
            if (string.Equals(PriorityFirstIds[i], id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>
    /// 过滤隐藏条目并把收藏条目排在前面；非收藏条目中四个指定应用排在最前，
    /// 其余保持原目录顺序。收藏之间保持原目录顺序。
    /// 未知/空白 Id 忽略；不修改传入集合。
    /// </summary>
    public static IReadOnlyList<CatalogItem> Organize(
        IEnumerable<CatalogItem> items,
        IReadOnlyList<string>? favoriteIds,
        IReadOnlyList<string>? hiddenIds)
    {
        ArgumentNullException.ThrowIfNull(items);

        var favorites = (favoriteIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.Ordinal);
        var hidden = (hiddenIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.Ordinal);

        return items
            .Where(item => item is not null && !hidden.Contains(item.Id))
            .OrderByDescending(item => favorites.Contains(item.Id))
            .ThenBy(item => favorites.Contains(item.Id) ? 0 : PriorityIndex(item.Id))
            .ToList();
    }

    /// <summary>标准列表布局的条目排序：四个指定应用排在最前，其余保持原目录顺序。</summary>
    public static IReadOnlyList<CatalogItem> Prioritize(IEnumerable<CatalogItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        return items
            .Where(item => item is not null)
            .OrderBy(item => PriorityIndex(item.Id))
            .ToList();
    }

    /// <summary>
    /// 构造磁贴右键菜单：前往官网/前往商店、分隔线、收藏或取消收藏、隐藏此磁贴。
    /// 全部为直属项，不产生二级子菜单。
    /// </summary>
    public static IReadOnlyList<CatalogTileAction> BuildContextMenu(CatalogItem item, bool isFavorite)
    {
        ArgumentNullException.ThrowIfNull(item);
        var openText = item.SourceKind == CatalogSourceKind.MicrosoftStore ? "前往商店" : "前往官网";
        return
        [
            new(CatalogTileActionKind.Open, openText, "\uE8A7"),
            new(CatalogTileActionKind.Separator, string.Empty, string.Empty),
            new(CatalogTileActionKind.Favorite, isFavorite ? "取消收藏" : "收藏此磁贴", "\uE734"),
            new(CatalogTileActionKind.Hide, "隐藏此磁贴", "\uE890"),
        ];
    }

    /// <summary>去重并去除空白项（保留 ID 原有顺序）。</summary>
    public static IReadOnlyList<string> NormalizeIds(IEnumerable<string>? ids)
        => (ids ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>在偏好中切换某条目的收藏状态，返回切换后的状态。</summary>
    public static bool ToggleFavorite(ICatalogTilePreferences preferences, string itemId)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return false;
        }

        var favorites = NormalizeIds(preferences.CatalogFavoriteItems).ToList();
        var isFavorite = !favorites.Contains(itemId, StringComparer.Ordinal);
        if (isFavorite)
        {
            favorites.Add(itemId);
        }
        else
        {
            favorites.RemoveAll(id => string.Equals(id, itemId, StringComparison.Ordinal));
        }

        preferences.CatalogFavoriteItems = favorites;
        return isFavorite;
    }

    /// <summary>在偏好中隐藏指定条目（幂等）。</summary>
    public static void Hide(ICatalogTilePreferences preferences, string itemId)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return;
        }

        var hidden = NormalizeIds(preferences.CatalogHiddenItems).ToList();
        if (!hidden.Contains(itemId, StringComparer.Ordinal))
        {
            hidden.Add(itemId);
            preferences.CatalogHiddenItems = hidden;
        }
    }

    /// <summary>取消隐藏（用于恢复显示），幂等。</summary>
    public static void Unhide(ICatalogTilePreferences preferences, string itemId)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return;
        }

        var hidden = NormalizeIds(preferences.CatalogHiddenItems).ToList();
        if (hidden.RemoveAll(id => string.Equals(id, itemId, StringComparison.Ordinal)) > 0)
        {
            preferences.CatalogHiddenItems = hidden;
        }
    }
}
