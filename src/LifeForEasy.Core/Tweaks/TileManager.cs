using System.ComponentModel;
using System.Runtime.CompilerServices;
using LifeForEasy.Core.Setup;

namespace LifeForEasy.Core.Tweaks;

/// <summary>磁贴管理使用的偏好存储契约，对应 UserPreferences.FavoriteTweaks / HiddenTweaks。</summary>
public interface ITilePreferences
{
    /// <summary>收藏的磁贴 Id 列表。</summary>
    IReadOnlyList<string> FavoriteTweaks { get; set; }

    /// <summary>隐藏的磁贴 Id 列表。</summary>
    IReadOnlyList<string> HiddenTweaks { get; set; }
}

/// <summary>磁贴展示文案（名称、分类大标签、归类小标签），由界面层注入本地化结果。</summary>
public sealed record TileDisplayInfo(string Name, string CategoryLabel, string CategoryTagText);

/// <summary>标签筛选项：分类 Id 与展示名。</summary>
public sealed record TileCategoryFilter(string Id, string Label);

/// <summary>管理列表中的一个磁贴。可观察，界面只读绑定状态与派生文案。</summary>
public sealed class TileManagerItem : INotifyPropertyChanged
{
    private bool _isFavorite;
    private bool _isHidden;

    public TileManagerItem(
        string id,
        string name,
        string categoryId,
        string categoryLabel,
        string categoryTagText,
        bool isFavorite,
        bool isHidden,
        int baseOrder)
    {
        Id = id;
        Name = name;
        CategoryId = categoryId;
        CategoryLabel = categoryLabel;
        CategoryTagText = categoryTagText;
        _isFavorite = isFavorite;
        _isHidden = isHidden;
        BaseOrder = baseOrder;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>配置项稳定 Id。</summary>
    public string Id { get; }

    /// <summary>显示名称（与优化功能页同一取值策略）。</summary>
    public string Name { get; }

    /// <summary>分类 Id。</summary>
    public string CategoryId { get; }

    /// <summary>分类大标签（如「外观与交互」）。</summary>
    public string CategoryLabel { get; }

    /// <summary>归类小标签（外观 / 性能 / 隐私 / 存储 / 系统）。</summary>
    public string CategoryTagText { get; }

    /// <summary>定义在目录中的稳定基础顺序，用于收藏项之间的排序。</summary>
    public int BaseOrder { get; }

    /// <summary>是否收藏。</summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        internal set
        {
            if (_isFavorite == value)
            {
                return;
            }

            _isFavorite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FavoriteActionText));
        }
    }

    /// <summary>是否隐藏（隐藏项不再出现在优化功能页，但仍在管理列表中）。</summary>
    public bool IsHidden
    {
        get => _isHidden;
        internal set
        {
            if (_isHidden == value)
            {
                return;
            }

            _isHidden = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsVisible));
            OnPropertyChanged(nameof(VisibilityActionText));
        }
    }

    /// <summary>是否在优化功能页显示。</summary>
    public bool IsVisible => !IsHidden;

    /// <summary>收藏按钮文案。</summary>
    public string FavoriteActionText => IsFavorite ? "取消收藏" : "收藏";

    /// <summary>显示/隐藏按钮文案。</summary>
    public string VisibilityActionText => IsHidden ? "显示" : "隐藏";

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// 磁贴管理的纯逻辑：枚举目录中的全部定义（含已隐藏、深度项）、搜索/标签/仅看喜好筛选、
/// 喜好置顶排序，以及收藏/隐藏状态的持久化写入。不依赖 WinUI，可在测试进程直接验证。
/// 管理菜单的筛选只作用于 Query 的返回值，不修改优化功能页的标签偏好。
/// </summary>
public sealed class TileManager
{
    private readonly ITilePreferences _preferences;
    private readonly List<TileManagerItem> _items;

    public TileManager(
        TweakCatalog catalog,
        ITilePreferences preferences,
        Func<TweakDefinition, TileDisplayInfo> describe)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(describe);

        _preferences = preferences;
        var favorites = new HashSet<string>(preferences.FavoriteTweaks ?? [], StringComparer.Ordinal);
        var hidden = new HashSet<string>(preferences.HiddenTweaks ?? [], StringComparer.Ordinal);

        _items = [];
        foreach (var definition in OrderDefinitions(catalog))
        {
            var display = describe(definition);
            _items.Add(new TileManagerItem(
                definition.Id,
                display.Name,
                definition.CategoryId,
                display.CategoryLabel,
                display.CategoryTagText,
                favorites.Contains(definition.Id),
                hidden.Contains(definition.Id),
                _items.Count));
        }

        AllItems = _items;
        Categories = _items
            .Select(i => new TileCategoryFilter(i.CategoryId, i.CategoryLabel))
            .DistinctBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>目录中全部磁贴（不因隐藏、收藏、分类或进阶开关而省略）。</summary>
    public IReadOnlyList<TileManagerItem> AllItems { get; }

    /// <summary>出现过的分类标签，按基础顺序排列。</summary>
    public IReadOnlyList<TileCategoryFilter> Categories { get; }

    public int TotalCount => _items.Count;

    public int FavoriteCount => _items.Count(i => i.IsFavorite);

    public int HiddenCount => _items.Count(i => i.IsHidden);

    /// <summary>
    /// 过滤并排序管理列表：关键词（忽略大小写与首尾空白）匹配名称、分类大标签或归类小标签；
    /// <paramref name="categoryId"/> 为空表示全部标签；<paramref name="favoritesOnly"/> 只保留收藏。
    /// 结果始终为喜好磁贴在前，其余保持基础顺序。
    /// </summary>
    public IReadOnlyList<TileManagerItem> Query(
        string? searchText = null,
        string? categoryId = null,
        bool favoritesOnly = false)
    {
        var keyword = searchText?.Trim() ?? string.Empty;
        var category = categoryId?.Trim() ?? string.Empty;

        return _items
            .Where(i => !favoritesOnly || i.IsFavorite)
            .Where(i => category.Length == 0 || string.Equals(i.CategoryId, category, StringComparison.Ordinal))
            .Where(i => keyword.Length == 0
                || Contains(i.Name, keyword)
                || Contains(i.CategoryLabel, keyword)
                || Contains(i.CategoryTagText, keyword))
            .OrderByDescending(i => i.IsFavorite)
            .ThenBy(i => i.BaseOrder)
            .ToList();
    }

    /// <summary>设置收藏状态并写入偏好。未知 Id 返回 false 且不写入。</summary>
    public bool SetFavorite(string tweakId, bool isFavorite)
    {
        var item = Find(tweakId);
        if (item is null)
        {
            return false;
        }

        var favorites = Normalize(_preferences.FavoriteTweaks);
        if (isFavorite)
        {
            if (!favorites.Contains(tweakId, StringComparer.Ordinal))
            {
                favorites.Add(tweakId);
            }
        }
        else
        {
            favorites.RemoveAll(id => string.Equals(id, tweakId, StringComparison.Ordinal));
        }

        _preferences.FavoriteTweaks = favorites;
        item.IsFavorite = isFavorite;
        return true;
    }

    /// <summary>设置隐藏状态并写入偏好。未知 Id 返回 false 且不写入。</summary>
    public bool SetHidden(string tweakId, bool isHidden)
    {
        var item = Find(tweakId);
        if (item is null)
        {
            return false;
        }

        var hidden = Normalize(_preferences.HiddenTweaks);
        if (isHidden)
        {
            if (!hidden.Contains(tweakId, StringComparer.Ordinal))
            {
                hidden.Add(tweakId);
            }
        }
        else
        {
            hidden.RemoveAll(id => string.Equals(id, tweakId, StringComparison.Ordinal));
        }

        _preferences.HiddenTweaks = hidden;
        item.IsHidden = isHidden;
        return true;
    }

    public bool ToggleFavorite(string tweakId)
    {
        var item = Find(tweakId);
        return item is not null && SetFavorite(tweakId, !item.IsFavorite);
    }

    public bool ToggleHidden(string tweakId)
    {
        var item = Find(tweakId);
        return item is not null && SetHidden(tweakId, !item.IsHidden);
    }

    private TileManagerItem? Find(string tweakId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tweakId);
        return _items.FirstOrDefault(i => string.Equals(i.Id, tweakId, StringComparison.Ordinal));
    }

    /// <summary>去除空项与重复 Id，同时保留其他未知项，避免误删偏好。</summary>
    private static List<string> Normalize(IReadOnlyList<string>? ids)
        => (ids ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static bool Contains(string text, string keyword)
        => text.Contains(keyword, StringComparison.OrdinalIgnoreCase);

    /// <summary>基础顺序：分类按向导步骤 Order，其后按风险与 Id，与优化功能页的排列保持一致。</summary>
    private static IEnumerable<TweakDefinition> OrderDefinitions(TweakCatalog catalog)
    {
        var stepOrders = SetupSteps.All.ToDictionary(
            s => s.CategoryId,
            s => s.Order,
            StringComparer.Ordinal);

        return catalog.All
            .OrderBy(d => stepOrders.TryGetValue(d.CategoryId, out var order) ? order : int.MaxValue)
            .ThenBy(d => d.CategoryId, StringComparer.Ordinal)
            .ThenBy(d => d.Risk)
            .ThenBy(d => d.Id, StringComparer.Ordinal);
    }
}
